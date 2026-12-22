namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// Whether the source (the meter) delivers data: <c>offline</c> from start-up until the first reading,
/// <c>online</c> with it, <c>offline</c> again when no reading came in for 10 s. Measured from the time
/// of the last reading handed to the MQTT output; it does not depend on the serial source's own
/// receive timeout. A telegram that fails the CRC or the parse is not a reading.
/// </summary>
internal sealed class SourceAvailability
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public bool IsOnline { get; private set; }

    /// <summary>Returns true when the availability changed.</summary>
    public bool Update(DateTimeOffset? lastReadingAt, DateTimeOffset now)
    {
        var online = lastReadingAt is { } last && now - last < Timeout;
        if (online == IsOnline) return false;

        IsOnline = online;
        return true;
    }
}
