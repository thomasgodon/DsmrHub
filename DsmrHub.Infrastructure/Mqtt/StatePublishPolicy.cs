namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// When the state topic is published: when the JSON differs from the last one sent, at most once per
/// minimum interval, and at least once per heartbeat interval. Never while the source is offline.
/// </summary>
internal static class StatePublishPolicy
{
    /// <param name="json">The state as it is now.</param>
    /// <param name="lastJson">The state that was sent last; <c>null</c> when nothing was sent yet.</param>
    /// <param name="lastPublishedAt">When that was.</param>
    public static bool ShouldPublish(
        string json,
        string? lastJson,
        DateTimeOffset? lastPublishedAt,
        bool sourceOnline,
        DateTimeOffset now,
        TimeSpan minInterval,
        TimeSpan heartbeatInterval)
    {
        if (sourceOnline is false) return false;
        if (lastJson is null || lastPublishedAt is not { } last) return true;

        var since = now - last;
        if (since < minInterval) return false;

        return json != lastJson || since >= heartbeatInterval;
    }

    /// <summary>
    /// How long a changed state still has to wait for the minimum interval; zero when it may go now.
    /// The loop sleeps this long, so the newest values go out as soon as the interval allows.
    /// </summary>
    public static TimeSpan WaitForMinInterval(DateTimeOffset? lastPublishedAt, DateTimeOffset now, TimeSpan minInterval)
    {
        if (lastPublishedAt is not { } last) return TimeSpan.Zero;

        var remaining = last + minInterval - now;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
