using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DsmrHub.Domain;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// What the telegram tells about the meter itself. Known only after the first telegram, which is why
/// discovery waits for it. A field the telegram does not contain is <c>null</c> and left out.
/// </summary>
internal sealed record MeterDeviceInfo(string? Model, string? Serial)
{
    public static MeterDeviceInfo From(MeterReading reading) =>
        new(Clean(reading.Identification), Clean(reading.ElectricityEquipmentId));

    /// <summary>Keeps what is already known when a later telegram lacks a field.</summary>
    public MeterDeviceInfo MergedWith(MeterDeviceInfo? known) =>
        new(Model ?? known?.Model, Serial ?? known?.Serial);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Builds the Home Assistant device-based discovery message: one message that creates the device and
/// one entity per announced key, with units and classes, so the energy dashboard and long-term
/// statistics work without customising. The hub sets no entity ids: Home Assistant derives them and the
/// user is free to rename them. Unique ids are <c>&lt;device id&gt;_&lt;key&gt;</c> and never change.
/// </summary>
internal static class DiscoveryBuilder
{
    public const string DeviceName = "DSMR meter";
    public const string OriginName = "DsmrHub";
    public const string OriginUrl = "https://github.com/thomasgodon/DsmrHub";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <param name="announcedKeys">Only these entities are announced; see <see cref="AnnouncedKeys"/>.</param>
    public static string Build(MqttTopics topics, MeterDeviceInfo device, string version, IReadOnlySet<string> announcedKeys)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();

            writer.WriteStartObject("dev");
            writer.WriteStartArray("ids");
            writer.WriteStringValue(topics.DeviceId);
            writer.WriteEndArray();
            writer.WriteString("name", DeviceName);
            if (device.Model is not null) writer.WriteString("mdl", device.Model);
            if (device.Serial is not null) writer.WriteString("sn", device.Serial);
            writer.WriteEndObject();

            writer.WriteStartObject("o");
            writer.WriteString("name", OriginName);
            writer.WriteString("sw", version);
            writer.WriteString("url", OriginUrl);
            writer.WriteEndObject();

            // Both must be online: the hub (also its last will) and the meter.
            writer.WriteStartArray("availability");
            WriteAvailability(writer, topics.Status);
            WriteAvailability(writer, topics.Availability);
            writer.WriteEndArray();
            writer.WriteString("availability_mode", "all");

            writer.WriteString("state_topic", topics.State);

            writer.WriteStartObject("cmps");
            foreach (var entity in MeterEntities.All)
            {
                if (announcedKeys.Contains(entity.Key)) WriteComponent(writer, topics, entity);
            }

            writer.WriteEndObject();

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    public static string UniqueId(MqttTopics topics, string key) => $"{topics.DeviceId}_{key}";

    private static void WriteAvailability(Utf8JsonWriter writer, string topic)
    {
        writer.WriteStartObject();
        writer.WriteString("topic", topic);
        writer.WriteEndObject();
    }

    private static void WriteComponent(Utf8JsonWriter writer, MqttTopics topics, MeterEntity entity)
    {
        writer.WriteStartObject(entity.Key);
        writer.WriteString("p", entity.Platform);
        writer.WriteString("unique_id", UniqueId(topics, entity.Key));
        writer.WriteString("name", entity.Name);
        if (entity.Unit is not null) writer.WriteString("unit_of_measurement", entity.Unit);
        if (entity.DeviceClass is not null) writer.WriteString("device_class", entity.DeviceClass);
        if (entity.StateClass is not null) writer.WriteString("state_class", entity.StateClass);
        if (entity.Options is not null)
        {
            writer.WriteStartArray("options");
            foreach (var option in entity.Options) writer.WriteStringValue(option);
            writer.WriteEndArray();
        }

        writer.WriteString("value_template", entity.ValueTemplate);
        if (entity.AttributesTemplate is not null)
        {
            // The whole list, from the history topic, as the attributes of the entity that shows its newest entry.
            writer.WriteString("json_attributes_topic", topics.History);
            writer.WriteString("json_attributes_template", entity.AttributesTemplate);
        }

        if (entity.EnabledByDefault is false) writer.WriteBoolean("enabled_by_default", false);
        if (entity.Diagnostic) writer.WriteString("entity_category", "diagnostic");
        writer.WriteEndObject();
    }
}
