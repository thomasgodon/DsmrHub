using DsmrHub.Domain;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// The entities worth announcing: the keys whose value has been non-<c>null</c> at least once since the
/// hub started. So a meter without gas gets no gas entities, and a single-phase meter no L2 and L3.
/// The set only grows while the hub runs: a value that was announced and later turns <c>null</c> shows
/// as unknown in Home Assistant, it is not taken away.
/// </summary>
internal sealed class AnnouncedKeys
{
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

    public IReadOnlySet<string> Keys => _keys;

    public int Count => _keys.Count;

    /// <summary>Returns true when the reading delivered a value for the first time, so the set grew.</summary>
    public bool Observe(MeterReading reading)
    {
        var grew = false;
        foreach (var entity in MeterEntities.All)
        {
            if (entity.Read(reading) is not null && _keys.Add(entity.Key)) grew = true;
        }

        return grew;
    }
}
