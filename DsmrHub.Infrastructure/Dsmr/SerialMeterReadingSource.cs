using System.Diagnostics;
using System.IO.Ports;
using System.Text;
using DsmrHub.Application.Abstractions;
using DsmrHub.Application.Dashboard;
using DsmrHub.Application.Health;
using DsmrHub.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DsmrHub.Infrastructure.Dsmr;

/// <summary>
/// Reads raw DSMR telegrams from a serial port and forwards them to the ingestion use case.
/// Keeps the hardware behavior of the original <c>DsmrClient</c> (event-based receive, buffering
/// queue, receive-timeout reconnect loop) and reassembles the received chunks into complete
/// telegrams with <see cref="TelegramFramer"/> before ingesting them. Tells the dashboard whether the
/// port is open.
/// </summary>
internal sealed class SerialMeterReadingSource : IMeterReadingSource, ISourceStatusProvider
{
    public const string SourceName = "Serial";

    /// <summary>The read loop's name in the hub's health.</summary>
    public const string LoopName = "meter reading";

    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly ILogger<SerialMeterReadingSource> _logger;
    private readonly SerialPort _serialPort;
    private readonly DsmrOptions _options;
    private readonly HubHeartbeat _heartbeat;
    private readonly ITelegramIngestionService _ingestionService;
    private readonly Queue<string> _queue = new();
    private readonly TelegramFramer _framer = new();
    private readonly object _queueLock = new();
    private readonly Stopwatch _receiveTimeoutTimer = new();
    private readonly Stopwatch _lastReceivedTimeTimer = new();
    private DateTime? _lastReceivedTime;

    // Whether the port is open. Written by the read loop, read by the dashboard's HTTP requests, which
    // must not touch the SerialPort itself while the loop opens and closes it.
    private volatile bool _portOpen;

    public SerialMeterReadingSource(
        ILogger<SerialMeterReadingSource> logger,
        ITelegramIngestionService ingestionService,
        IOptions<DsmrOptions> options,
        HubHeartbeat heartbeat)
    {
        _logger = logger;
        _ingestionService = ingestionService;
        _options = options.Value;
        _heartbeat = heartbeat;
        _heartbeat.Watch(LoopName, ReconnectDelay);

        _serialPort = new SerialPort
        {
            PortName = _options.ComPort,
            BaudRate = _options.BaudRate,
            StopBits = (StopBits)_options.StopBits,
            DataBits = _options.DataBits,
            Parity = (Parity)_options.Parity,
        };

        _lastReceivedTimeTimer.Start();
    }

    /// <summary>
    /// For the dashboard: the port is open. A meter that sends nothing is still connected, until the
    /// receive timeout closes the port to open it again.
    /// </summary>
    public SourceStatus GetStatus() => new(SourceName, _portOpen);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        while (cancellationToken.IsCancellationRequested is false)
        {
            // Also while the port cannot be opened: a missing meter is not a hub that hangs.
            _heartbeat.Beat(LoopName);

            try
            {
                _serialPort.DataReceived += (_, _) =>
                {
                    lock (_queueLock)
                    {
                        _queue.Enqueue(_serialPort.ReadExisting());
                    }
                };
                _serialPort.Open();
                _portOpen = true;
                _logger.LogInformation("Connected on {port}", _options.ComPort);
                await ProcessReceivedData(cancellationToken);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "{message}", e.Message);
            }
            finally
            {
                // Whatever ended the pass (the receive timeout closed the port, the adapter was pulled,
                // the host stops): the loop no longer reads from it.
                _portOpen = false;
            }

            if (cancellationToken.IsCancellationRequested) break;

            _logger.LogInformation("Reconnecting in 5 seconds...");
            await Task.Delay(ReconnectDelay, cancellationToken);
        }
    }

    private async Task ProcessReceivedData(CancellationToken cancellationToken)
    {
        var chunk = new StringBuilder();
        _framer.Reset();
        _receiveTimeoutTimer.Restart();
        while (cancellationToken.IsCancellationRequested is false && _serialPort.IsOpen)
        {
            await Task.Delay(100, cancellationToken);
            _heartbeat.Beat(LoopName);

            // print last received every minute
            if (_lastReceivedTimeTimer.Elapsed > TimeSpan.FromMinutes(1) && _lastReceivedTime is not null)
            {
                _logger.LogInformation("Last telegram received at: {time}", _lastReceivedTime);
                _lastReceivedTimeTimer.Restart();
            }

            // stop loop, disconnect to trigger reconnect
            if (_receiveTimeoutTimer.Elapsed > _options.ReceiveTimeout)
            {
                _logger.LogWarning("Nothing received after {timeout}. Closing connection...", _options.ReceiveTimeout);
                _serialPort.Close();
                break;
            }

            lock (_queueLock)
            {
                if (_queue.Count == 0)
                {
                    continue;
                }

                while (_queue.Count > 0)
                {
                    chunk.Append(_queue.Dequeue());
                }
            }

            _receiveTimeoutTimer.Restart();

            // A telegram regularly spans several reads, so only complete ones are ingested.
            var telegrams = _framer.Append(chunk.ToString());
            chunk.Clear();

            foreach (var telegram in telegrams)
            {
                _lastReceivedTime = DateTime.Now;
                _logger.LogTrace("{telegram}", telegram);
                await _ingestionService.IngestAsync(telegram, cancellationToken);
            }
        }

        if (_serialPort.IsOpen is false)
        {
            _logger.LogInformation("Connection to {port} closed", _options.ComPort);
        }
    }
}
