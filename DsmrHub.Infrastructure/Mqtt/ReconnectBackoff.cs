namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>The wait before the next connect attempt: 1, 2, 4, 8, 16, 30, 30 … s.</summary>
internal sealed class ReconnectBackoff
{
    public static readonly TimeSpan Initial = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Maximum = TimeSpan.FromSeconds(30);

    private TimeSpan _next = Initial;

    /// <summary>Returns the wait for this attempt and doubles it for the next one, up to the cap.</summary>
    public TimeSpan Next()
    {
        var current = _next;
        var doubled = current + current;
        _next = doubled > Maximum ? Maximum : doubled;
        return current;
    }

    /// <summary>Called after a successful connect: the next failure starts at 1 s again.</summary>
    public void Reset() => _next = Initial;
}
