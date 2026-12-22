using DsmrHub.Domain;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>A reading together with the moment the hub received it.</summary>
internal sealed record ReceivedReading(MeterReading Reading, DateTimeOffset ReceivedAt);

/// <summary>
/// Holds at most one reading: a newer one replaces an older one that was not taken yet (newest wins, no
/// growing queue). This is all the reading loop ever touches of the MQTT output.
/// </summary>
internal sealed class LatestReadingSlot
{
    private ReceivedReading? _latest;

    public void Offer(MeterReading reading, DateTimeOffset receivedAt) =>
        Interlocked.Exchange(ref _latest, new ReceivedReading(reading, receivedAt));

    /// <summary>Takes the reading and empties the slot; <c>null</c> when nothing new came in.</summary>
    public ReceivedReading? Take() => Interlocked.Exchange(ref _latest, null);
}
