using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DsmrHub.Domain;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// Turns a reading into the history JSON: the two lists a telegram carries, the long power-failure log
/// and the monthly peak history, in the order the meter delivers them. They have their own topic
/// because they change once a month or after an outage, while the state changes every second; the
/// state stays one flat object. A list the meter does not deliver is <c>null</c>, an empty one is
/// <c>[]</c>. The field names and units are a public interface, like the state keys.
/// </summary>
internal static class MeterHistoryBuilder
{
    public const string PowerFailureLog = "power_failure_log";
    public const string MaxDemandHistory = "max_demand_history";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        // The default encoder would write the "+" of a time zone offset as \u002B.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary><c>null</c> when the meter delivers neither list: there is nothing to publish then.</summary>
    public static string? Build(MeterReading reading)
    {
        var failures = reading.Electricity.PowerFailureLog;
        var peaks = reading.Electricity.MaxDemandHistory;
        if (failures is null && peaks is null) return null;

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();

            writer.WritePropertyName(PowerFailureLog);
            if (failures is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStartArray();
                foreach (var failure in failures)
                {
                    writer.WriteStartObject();
                    writer.WriteString("end", MeterEntities.Iso8601(failure.EndTime));
                    writer.WriteNumber("duration", (long)Math.Round(failure.Duration.TotalSeconds)); // seconds
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WritePropertyName(MaxDemandHistory);
            if (peaks is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStartArray();
                foreach (var month in peaks)
                {
                    writer.WriteStartObject();
                    // The meter stamps a month when it closes it: the first instant of the next month.
                    writer.WriteString("period_end", MeterEntities.Iso8601(month.PeriodStart));
                    writer.WriteString("peak_timestamp", MeterEntities.Iso8601(month.PeakOccurredAt));
                    writer.WritePropertyName("peak"); // whole watts, like every power in the state
                    MeterStateBuilder.WriteValue(writer, MeterEntities.Rounded(month.Peak.Watts, 0));
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
