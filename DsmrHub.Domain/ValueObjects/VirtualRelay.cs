namespace DsmrHub.Domain.ValueObjects;

/// <summary>
/// One of the meter's virtual relays (OBIS 0-n:96.3.10, n = 1..4; e-MUCS 2.x): its number and the
/// state as delivered, 0 = disconnected, 1 = connected.
/// </summary>
public sealed record VirtualRelay(int Number, int State)
{
    public bool IsConnected => State == 1;
}
