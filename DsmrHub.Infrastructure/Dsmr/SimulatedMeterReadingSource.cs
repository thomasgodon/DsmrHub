using DsmrHub.Application.Abstractions;
using DsmrHub.Application.Dashboard;
using DsmrHub.Application.Health;
using DsmrHub.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DsmrHub.Infrastructure.Dsmr;

/// <summary>
/// Drives a <see cref="SyntheticTelegramGenerator"/>, forwarding one freshly generated, checksum-valid
/// telegram to the ingestion use case at the configured rate. Replaces the real serial source when
/// <see cref="DsmrOptions.UseSimulator"/> is enabled, so every sink and the dashboard receive live,
/// continuously-changing readings without any meter hardware.
/// </summary>
internal sealed class SimulatedMeterReadingSource : IMeterReadingSource, ISourceStatusProvider
{
    public const string SourceName = "Simulator";

    private readonly ILogger<SimulatedMeterReadingSource> _logger;
    private readonly ITelegramIngestionService _ingestionService;
    private readonly DsmrOptions _options;
    private readonly HubHeartbeat _heartbeat;
    private readonly TimeSpan _interval;
    private readonly SyntheticTelegramGenerator _generator = new();

    // Written by the loop, read by the dashboard's HTTP requests.
    private volatile bool _running;

    public SimulatedMeterReadingSource(
        ILogger<SimulatedMeterReadingSource> logger,
        ITelegramIngestionService ingestionService,
        IOptions<DsmrOptions> options,
        HubHeartbeat heartbeat)
    {
        _logger = logger;
        _ingestionService = ingestionService;
        _options = options.Value;
        _interval = TimeSpan.FromSeconds(_options.SimulationRateInSeconds ?? 1);
        _heartbeat = heartbeat;
        _heartbeat.Watch(SerialMeterReadingSource.LoopName, _interval);
    }

    /// <summary>For the dashboard: named as what it is, and connected for as long as it runs.</summary>
    public SourceStatus GetStatus() => new(SourceName, _running);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Simulation starting...");

        _running = true;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                _heartbeat.Beat(SerialMeterReadingSource.LoopName);
                await _ingestionService.IngestAsync(_generator.Next(), cancellationToken);
                await Task.Delay(_interval, cancellationToken);
            }
        }
        finally
        {
            _running = false;
        }
    }
}
