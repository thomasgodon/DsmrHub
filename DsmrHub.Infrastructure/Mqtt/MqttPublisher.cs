using System.Threading.Channels;
using DsmrHub.Application.Dashboard;
using DsmrHub.Domain;
using DsmrHub.Infrastructure.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>
/// Owns the one connection to the user's MQTT broker and does all MQTT work on its own background
/// loop, so nothing MQTT does can delay a telegram: the reading loop only hands over the latest reading
/// through <see cref="Offer"/> (newest wins, no growing queue).
/// The loop wakes on a new reading and on a 1 s tick. Each wake is one <see cref="PassAsync"/>: take
/// in the newest reading, connect when it is time to, then publish what is due, in this order: the
/// hub's status, Home Assistant discovery, the meter's availability, the state JSON, the history JSON. What is due and
/// what it looks like is decided by plain classes (<see cref="SourceAvailability"/>,
/// <see cref="StatePublishPolicy"/>, <see cref="AnnouncedKeys"/>, <see cref="MeterStateBuilder"/>,
/// <see cref="DiscoveryBuilder"/>); this class only strings them together. Connect failures are retried
/// with a back-off of 1 to 30 s. The broker learns that the hub is gone through the last will, or
/// through the <c>offline</c> the hub publishes itself on a normal stop.
/// </summary>
internal sealed class MqttPublisher : BackgroundService, IOutputStatusProvider
{
    public const string OutputName = "mqtt";
    public const string OutputLabel = "MQTT";

    /// <summary>The loop's heartbeat: how long it sleeps when no reading wakes it.</summary>
    internal static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

    private readonly ILogger<MqttPublisher> _logger;
    private readonly MqttConfiguration _configuration;
    private readonly IMqttConnectionFactory _connectionFactory;
    private readonly TimeProvider _time;
    private readonly string _version;
    private readonly Func<TimeSpan> _birthDelay;
    private readonly LatestReadingSlot _slot = new();
    private readonly ReconnectBackoff _backoff = new();
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    // Set by the MQTT library's thread when Home Assistant's birth message arrives; taken by the loop.
    private int _birthReceived;

    // What the dashboard shows. Replaced as a whole by the loop, read by HTTP requests.
    private volatile OutputStatus _status;

    // Everything below is touched by the loop only.
    private IMqttConnection? _connection;
    private bool _connected;
    private string? _lastConnectFailure;
    private DateTimeOffset _nextConnectAttempt = DateTimeOffset.MinValue;

    private readonly SourceAvailability _availability = new();
    private readonly AnnouncedKeys _announced = new();
    private ReceivedReading? _latest;
    private MeterDeviceInfo? _device;
    private string? _stateJson;

    // The state without what ticks by nature (the telegram timestamp): what "changed" is decided on.
    private string? _stateComparable;
    private string? _lastStateComparable;
    private DateTimeOffset? _lastStateAt;
    private string? _historyJson;
    private string? _lastHistoryJson;
    private DateTimeOffset? _birthResendAt;

    // What still has to go out. Set after a connect and when something changed; cleared once sent.
    private bool _statusDue;
    private bool _subscriptionDue;
    private bool _discoveryDue;
    private bool _availabilityDue;
    private bool _stateDue;
    private bool _historyDue;

    public MqttPublisher(
        ILogger<MqttPublisher> logger,
        IOptions<MqttOptions> options,
        IOptions<DsmrOptions> dsmrOptions,
        IMqttConnectionFactory connectionFactory,
        TimeProvider time)
        : this(logger, options, dsmrOptions, connectionFactory, time, HubVersion.Current, RandomBirthDelay)
    {
    }

    /// <param name="version">Reported in discovery as the origin's software version.</param>
    /// <param name="birthDelay">How long to wait after Home Assistant's birth message before sending discovery again.</param>
    internal MqttPublisher(
        ILogger<MqttPublisher> logger,
        IOptions<MqttOptions> options,
        IOptions<DsmrOptions> dsmrOptions,
        IMqttConnectionFactory connectionFactory,
        TimeProvider time,
        string version,
        Func<TimeSpan> birthDelay)
    {
        _logger = logger;
        _configuration = MqttConfiguration.From(options.Value, dsmrOptions.Value.UseSimulator);
        _connectionFactory = connectionFactory;
        _time = time;
        _version = version;
        _birthDelay = birthDelay;
        _status = StatusFor(_configuration.State switch
        {
            MqttConfigurationState.Disabled => OutputStates.Disabled,
            MqttConfigurationState.NotConfigured => OutputStates.NotConfigured,
            _ => OutputStates.Connecting,
        });
    }

    /// <summary>For the dashboard: enabled, connected, where to, and when the state was last published.</summary>
    public OutputStatus GetStatus() => _status;

    private void Report(string state) => _status = StatusFor(state);

    private OutputStatus StatusFor(string state) => new(
        OutputName,
        state,
        Enabled: _configuration.Options.Enabled,
        Connected: state == OutputStates.Connected,
        Host: _configuration.Host,
        Port: _configuration.Host is null ? null : _configuration.Port,
        LastPublish: _lastStateAt,
        Label: OutputLabel);

    /// <summary>
    /// Hands the latest reading to the MQTT output. Returns at once in every connection state, never
    /// touches the network and never throws; a reading that was not picked up yet is replaced.
    /// </summary>
    public void Offer(MeterReading reading)
    {
        if (_configuration.IsReady is false) return;

        _slot.Offer(reading, _time.GetUtcNow());
        _signal.Writer.TryWrite(true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogConfiguration();
        if (_configuration.IsReady is false) return;

        try
        {
            while (stoppingToken.IsCancellationRequested is false)
            {
                var wait = Tick;
                try
                {
                    wait = await PassAsync(stoppingToken);
                }
                catch (Exception ex) when (stoppingToken.IsCancellationRequested is false)
                {
                    // Nothing in a pass may end the service: an unhandled exception in a hosted service
                    // stops the whole hub.
                    _logger.LogError(ex, "MQTT pass failed: {message}", ex.Message);
                }

                await WaitForWorkAsync(wait, stoppingToken);
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // Host is stopping.
        }
        finally
        {
            await ShutdownAsync();
        }
    }

    /// <summary>Logs, once, why MQTT is off or what the user should know about the way it is on.</summary>
    internal void LogConfiguration()
    {
        if (_configuration.State == MqttConfigurationState.NotConfigured)
        {
            if (_configuration.Host is null)
            {
                // MQTT is on by default, so this is also what a hub that does not use MQTT says: a
                // warning that tells what to do, not an error.
                _logger.LogWarning(
                    "MQTT is on, but MqttOptions:Host is not set: the hub runs without MQTT. " +
                    "Set MqttOptions__Host to your broker, or MqttOptions__Enabled=false if you do not use MQTT.");
                return;
            }

            _logger.LogError("MQTT is enabled but not usable, the hub runs without it: {error}", _configuration.Error);
            return;
        }

        foreach (var warning in _configuration.Warnings)
        {
            _logger.LogWarning("{warning}", warning);
        }
    }

    /// <summary>
    /// One pass of the loop: take in the newest reading, connect when it is time to, then publish what
    /// is due. Returns how long the loop may sleep when no reading wakes it earlier.
    /// </summary>
    internal async Task<TimeSpan> PassAsync(CancellationToken cancellationToken)
    {
        if (_configuration.IsReady is false) return Tick;

        var now = _time.GetUtcNow();
        if (_connection is null)
        {
            _connection = _connectionFactory.Create(_configuration);
            _connection.MessageReceived += OnMessageReceived;
        }

        // Readings are taken in also while the broker is away, so the source's availability and the
        // set of announced entities stay right.
        Absorb(now);

        if (_connection.IsConnected is false)
        {
            if (_connected)
            {
                _logger.LogWarning("Connection to MQTT broker {host}:{port} lost", _configuration.Host, _configuration.Port);
                MarkDisconnected(now);
            }

            if (now < _nextConnectAttempt) return Tick;
            if (await TryConnectAsync(cancellationToken) is false) return Tick;
        }

        try
        {
            await PublishDueAsync(now, cancellationToken);
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested is false)
        {
            // A publish that fails or is not acknowledged in time: treat the connection as gone, so that
            // everything is sent again after the reconnect.
            _logger.LogWarning("Publishing to MQTT broker {host}:{port} failed, reconnecting: {reason}", _configuration.Host, _configuration.Port, Describe(ex));
            MarkDisconnected(_time.GetUtcNow());
            await DisconnectQuietlyAsync();
            return Tick;
        }

        return NextWake(now);
    }

    /// <summary>
    /// Takes the newest reading out of the slot and works out what follows from it: whether the source
    /// is online, and whether discovery has something new to say.
    /// </summary>
    private void Absorb(DateTimeOffset now)
    {
        if (_slot.Take() is { } received)
        {
            _latest = received;
            _stateJson = MeterStateBuilder.Build(received.Reading);
            _stateComparable = MeterStateBuilder.BuildComparable(received.Reading);

            // A telegram without the lists (an incomplete one) does not take back what was published.
            _historyJson = MeterHistoryBuilder.Build(received.Reading) ?? _historyJson;

            // A value that shows up for the first time (a gas meter is added, the first telegram was
            // incomplete) is a new entity; a changed serial or model is new device information.
            if (_announced.Observe(received.Reading)) _discoveryDue = true;

            var device = MeterDeviceInfo.From(received.Reading).MergedWith(_device);
            if (device != _device)
            {
                _device = device;
                _discoveryDue = true;
            }
        }

        if (_availability.Update(_latest?.ReceivedAt, now))
        {
            _availabilityDue = true;

            // Back online: the state goes out at once, not at the next change or heartbeat.
            if (_availability.IsOnline) _stateDue = true;
        }

        // Home Assistant (re)started: send discovery again, a little later so that not every device
        // on the broker answers in the same instant.
        if (Interlocked.Exchange(ref _birthReceived, 0) == 1)
        {
            _birthResendAt ??= now + _birthDelay();
        }

        if (_birthResendAt is { } resendAt && now >= resendAt)
        {
            _birthResendAt = null;
            _discoveryDue = true;
        }
    }

    /// <summary>
    /// The loop normally sleeps one tick. It comes back sooner for a changed state that had to wait for
    /// the minimum interval (so the newest values go out as soon as that allows) and for a discovery
    /// that is scheduled after a birth message.
    /// </summary>
    private TimeSpan NextWake(DateTimeOffset now)
    {
        var wait = Tick;

        if (_availability.IsOnline && _stateComparable is not null && _stateComparable != _lastStateComparable)
        {
            Sooner(StatePublishPolicy.WaitForMinInterval(_lastStateAt, now, _configuration.Options.MinPublishInterval));
        }

        if (_birthResendAt is { } resendAt) Sooner(resendAt - now);

        return wait;

        void Sooner(TimeSpan candidate)
        {
            if (candidate > TimeSpan.Zero && candidate < wait) wait = candidate;
        }
    }

    private async Task<bool> TryConnectAsync(CancellationToken cancellationToken)
    {
        var topics = _configuration.Topics;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);

            await _connection!.ConnectAsync(new MqttMessage(topics.Status, MqttTopics.Offline, Qos: 1, Retain: true), timeout.Token);
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested is false)
        {
            // One line per state change, not one per attempt: log again only when the reason differs.
            var reason = Describe(ex);
            if (reason != _lastConnectFailure)
            {
                _lastConnectFailure = reason;
                _logger.LogWarning(
                    "Could not connect to MQTT broker {host}:{port}: {reason}. Retrying with a back-off of {initial} to {maximum} s",
                    _configuration.Host, _configuration.Port, reason, ReconnectBackoff.Initial.TotalSeconds, ReconnectBackoff.Maximum.TotalSeconds);
            }

            _nextConnectAttempt = _time.GetUtcNow() + _backoff.Next();
            await DisconnectQuietlyAsync();
            return false;
        }

        _connected = true;
        _lastConnectFailure = null;
        _backoff.Reset();

        // After every connect: status, discovery, availability, and the state when the source is online.
        // The session is clean, so the subscription has to be made again as well.
        _statusDue = true;
        _subscriptionDue = _configuration.Options.DiscoveryEnabled;
        _discoveryDue = _configuration.Options.DiscoveryEnabled;
        _availabilityDue = true;
        _stateDue = true;
        _historyDue = true;
        Report(OutputStates.Connected);
        _logger.LogInformation("Connected to MQTT broker {host}:{port} as {clientId}", _configuration.Host, _configuration.Port, _configuration.ClientId);
        return true;
    }

    /// <summary>Publishes whatever is due, in the contract's order. Throws when the broker does not take it.</summary>
    private async Task PublishDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var connection = _connection!;
        var topics = _configuration.Topics;
        var options = _configuration.Options;
        var statusSent = false;

        if (_statusDue)
        {
            await PublishStatusAsync();
            _statusDue = false;
        }

        if (_subscriptionDue)
        {
            // The hub's only subscription: Home Assistant's birth message.
            await connection.SubscribeAsync(topics.DiscoveryStatus, qos: 1, cancellationToken);
            _subscriptionDue = false;
        }

        // Discovery waits for the first reading: serial, model and the entities to announce are known
        // only then. Not retained: retained discovery brings deleted entities back.
        if (options.DiscoveryEnabled && _discoveryDue && _device is not null && _announced.Count > 0)
        {
            var payload = DiscoveryBuilder.Build(topics, _device, _version, _announced.Keys);
            await connection.PublishAsync(new MqttMessage(topics.Discovery, payload, Qos: 1, Retain: false), cancellationToken);
            _discoveryDue = false;

            // After every discovery message: status, availability, state and history again, for the
            // entities Home Assistant has just created.
            if (statusSent is false) await PublishStatusAsync();
            _availabilityDue = true;
            _stateDue = true;
            _historyDue = true;
        }

        if (_availabilityDue)
        {
            var payload = _availability.IsOnline ? MqttTopics.Online : MqttTopics.Offline;
            await connection.PublishAsync(new MqttMessage(topics.Availability, payload, Qos: 1, Retain: true), cancellationToken);
            _availabilityDue = false;
        }

        // Nothing goes to the state topic while the source is offline, not even the heartbeat: the
        // retained state keeps the last values and the availability topic says they are stale.
        if (_availability.IsOnline is false || _stateJson is null || _stateComparable is null) return;

        var due = _stateDue || StatePublishPolicy.ShouldPublish(
            _stateComparable, _lastStateComparable, _lastStateAt, sourceOnline: true, now, options.MinPublishInterval, options.HeartbeatInterval);
        if (due)
        {
            await connection.PublishAsync(new MqttMessage(topics.State, _stateJson, Qos: 0, Retain: true), cancellationToken);
            _lastStateComparable = _stateComparable;
            _lastStateAt = now;
            _stateDue = false;
            Report(OutputStates.Connected);
        }

        // The lists change once a month or after an outage, so they go out only when they differ from
        // what was sent (and after a connect or a discovery). No heartbeat, hence QoS 1.
        if (_historyJson is not null && (_historyDue || _historyJson != _lastHistoryJson))
        {
            await connection.PublishAsync(new MqttMessage(topics.History, _historyJson, Qos: 1, Retain: true), cancellationToken);
            _lastHistoryJson = _historyJson;
            _historyDue = false;
        }

        async Task PublishStatusAsync()
        {
            await connection.PublishAsync(new MqttMessage(topics.Status, MqttTopics.Online, Qos: 1, Retain: true), cancellationToken);
            statusSent = true;
        }
    }

    /// <summary>Runs on a thread of the MQTT library: only leaves a note for the loop and wakes it.</summary>
    private void OnMessageReceived(string topic, string payload)
    {
        if (topic != _configuration.Topics.DiscoveryStatus) return;
        if (payload.Trim() != MqttTopics.Online) return;

        Interlocked.Exchange(ref _birthReceived, 1);
        _signal.Writer.TryWrite(true);
    }

    private void MarkDisconnected(DateTimeOffset now)
    {
        _connected = false;
        _nextConnectAttempt = now + _backoff.Next();
        Report(OutputStates.Connecting);
    }

    /// <summary>On a normal stop: say <c>offline</c> ourselves (a broker sends no will after a clean disconnect), then disconnect.</summary>
    private async Task ShutdownAsync()
    {
        var connection = _connection;
        if (connection is null) return;
        _connection = null;
        connection.MessageReceived -= OnMessageReceived;

        try
        {
            if (_connected && connection.IsConnected)
            {
                using var timeout = new CancellationTokenSource(StopTimeout);
                await connection.PublishAsync(new MqttMessage(_configuration.Topics.Status, MqttTopics.Offline, Qos: 1, Retain: true), timeout.Token);
                await connection.DisconnectAsync(timeout.Token);
                _logger.LogInformation("Disconnected from MQTT broker {host}:{port}", _configuration.Host, _configuration.Port);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Error while disconnecting from MQTT broker {host}:{port}: {reason}", _configuration.Host, _configuration.Port, Describe(ex));
        }
        finally
        {
            _connected = false;
            Report(OutputStates.Connecting);
            await connection.DisposeAsync();
        }
    }

    private async Task DisconnectQuietlyAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(StopTimeout);
            await _connection!.DisconnectAsync(timeout.Token);
        }
        catch
        {
            // Already gone.
        }
    }

    /// <summary>Sleeps until a reading comes in or <paramref name="wait"/> has passed.</summary>
    private async Task WaitForWorkAsync(TimeSpan wait, CancellationToken stoppingToken)
    {
        using var tick = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        tick.CancelAfter(wait);
        try
        {
            await _signal.Reader.ReadAsync(tick.Token);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested is false)
        {
            // The tick.
        }
    }

    /// <summary>1 to 5 s, so that the devices on a broker do not all answer a birth message at once.</summary>
    private static TimeSpan RandomBirthDelay() => TimeSpan.FromMilliseconds(Random.Shared.Next(1000, 5001));

    /// <summary>
    /// The reason to log. The MQTT library wraps the real cause ("connection refused") in a generic
    /// "error while connecting", so take the innermost exception; the connection's own refusals
    /// (certificate, connect result) already say what is wrong.
    /// </summary>
    private static string Describe(Exception ex)
    {
        var cause = ex is InvalidOperationException ? ex : ex.GetBaseException();

        return cause is OperationCanceledException or TimeoutException
            ? $"no answer within {ConnectTimeout.TotalSeconds} s"
            : cause.Message.TrimEnd('.', ' ');
    }
}
