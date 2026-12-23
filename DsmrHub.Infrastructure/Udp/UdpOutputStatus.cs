using DsmrHub.Application.Dashboard;
using DsmrHub.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace DsmrHub.Infrastructure.Udp;

/// <summary>
/// What the dashboard shows about the UDP output. UDP has no connection to be up or down, and
/// <see cref="UdpMeterReadingHandler"/> is created anew for every reading, so this is the configuration
/// and nothing else: off, on without a host to send to, or on.
/// </summary>
internal sealed class UdpOutputStatus : IOutputStatusProvider
{
    public const string OutputName = "udp";
    public const string OutputLabel = "UDP";

    private readonly UdpOptions _options;

    public UdpOutputStatus(IOptions<UdpOptions> options)
    {
        _options = options.Value;
    }

    public OutputStatus GetStatus()
    {
        var hasHost = string.IsNullOrWhiteSpace(_options.Host) is false;

        var state = _options.Enabled is false ? OutputStates.Disabled
            : hasHost ? OutputStates.On
            : OutputStates.NotConfigured;

        return new OutputStatus(
            OutputName,
            state,
            Enabled: _options.Enabled,
            Connected: false,
            Host: hasHost ? _options.Host : null,
            Port: null,
            LastPublish: null,
            Label: OutputLabel);
    }
}
