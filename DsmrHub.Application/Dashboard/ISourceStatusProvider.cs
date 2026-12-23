namespace DsmrHub.Application.Dashboard;

/// <summary>
/// What the dashboard shows about where the telegrams come from. Never carries the device's path.
/// </summary>
/// <param name="Name">What a person calls the source: <c>Serial</c> or <c>Simulator</c>.</param>
/// <param name="Connected">
/// The hub holds the source right now (the serial port is open). It does not say that telegrams arrive:
/// an open port on a silent meter is connected.
/// </param>
public sealed record SourceStatus(string Name, bool Connected);

/// <summary>
/// Port for the telegram source to tell the dashboard whether it is connected. Asked on demand, like
/// <see cref="IOutputStatusProvider"/>, and for the same reason: with a source that is not connected no
/// telegram arrives, so nothing would be pushed. Called from HTTP requests, so from any thread.
/// </summary>
public interface ISourceStatusProvider
{
    SourceStatus GetStatus();
}
