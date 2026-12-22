namespace DsmrHub.Application.Dashboard;

/// <summary>
/// What the dashboard shows about an output. Never carries a user name or a password.
/// </summary>
/// <param name="Name">The output, e.g. <c>mqtt</c>.</param>
/// <param name="State">One of the <see cref="OutputStates"/>.</param>
/// <param name="Enabled">The output is switched on in the configuration.</param>
/// <param name="Connected">The output has a working connection right now.</param>
/// <param name="Host">Where it connects to, when configured.</param>
/// <param name="Port">The port it connects to, when configured.</param>
/// <param name="LastPublish">When the output last published the meter's state.</param>
public sealed record OutputStatus(
    string Name,
    string State,
    bool Enabled,
    bool Connected,
    string? Host,
    int? Port,
    DateTimeOffset? LastPublish);

public static class OutputStates
{
    /// <summary>Switched off.</summary>
    public const string Disabled = "disabled";

    /// <summary>Switched on, but an option is missing or wrong, so it does not run.</summary>
    public const string NotConfigured = "not_configured";

    /// <summary>Switched on and trying to reach the other side.</summary>
    public const string Connecting = "connecting";

    public const string Connected = "connected";
}

/// <summary>
/// Port for an output that can tell the dashboard how it is doing. Asked on demand, not pushed with the
/// meter snapshots: those only go out when a telegram arrives, and an output's state must stay correct
/// while the meter is silent.
/// </summary>
public interface IOutputStatusProvider
{
    OutputStatus GetStatus();
}
