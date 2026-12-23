using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DsmrHub.Domain;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// Turns a reading into the state JSON: one flat object with every key of <see cref="MeterEntities"/>,
/// always in the same order. A value the meter does not deliver is <c>null</c>, never <c>0</c>.
/// What ticks by nature (the telegram timestamp, a <see cref="MeterEntity.Volatile"/> key) is in the
/// published state but not in <see cref="BuildComparable"/>, so two readings with the same values give
/// the same comparable text and the publish policy can compare strings.
/// </summary>
internal static class MeterStateBuilder
{
    // Trailing zeros are dropped ("524", not "524.000"): a decimal keeps its scale, and kW * 1000 would
    // otherwise print the three decimals of the kW value. Never switches to exponent notation.
    private const string NumberFormat = "0.############################";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        // The default encoder would write the "+" of a time zone offset as \u002B.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The state as it is published: every key.</summary>
    public static string Build(MeterReading reading) => Build(reading, includeVolatile: true);

    /// <summary>The state without the volatile keys: what decides whether the state changed.</summary>
    public static string BuildComparable(MeterReading reading) => Build(reading, includeVolatile: false);

    private static string Build(MeterReading reading, bool includeVolatile)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            foreach (var entity in MeterEntities.All)
            {
                if (entity.Volatile && includeVolatile is false) continue;

                writer.WritePropertyName(entity.Key);
                WriteValue(writer, entity.Read(reading));
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    internal static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                // Invariant culture: a decimal point regardless of the thread culture.
                writer.WriteRawValue(number.ToString(NumberFormat, CultureInfo.InvariantCulture));
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            default:
                throw new InvalidOperationException($"Unsupported state value type {value.GetType().Name}");
        }
    }
}
