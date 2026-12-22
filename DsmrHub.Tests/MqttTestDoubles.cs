using DsmrHub.Infrastructure.Mqtt;

namespace DsmrHub.Tests;

/// <summary>A clock the test moves by hand.</summary>
internal sealed class FakeTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>
/// Stands in for the broker: records what the hub sends, and lets a test make the connect or a publish
/// fail, drop the connection, or deliver a message. It is its own factory.
/// </summary>
internal sealed class FakeMqttConnection : IMqttConnection, IMqttConnectionFactory
{
    private readonly object _gate = new();
    private readonly List<MqttMessage> _published = new();
    private readonly List<MqttMessage> _wills = new();
    private readonly List<(string Topic, int Qos)> _subscriptions = new();
    private volatile bool _isConnected;

    /// <summary>Runs inside every connect; throw or never complete to simulate a broker that is down.</summary>
    public Func<CancellationToken, Task>? OnConnect { get; set; }

    /// <summary>When set, every publish fails with it.</summary>
    public Exception? PublishFailure { get; set; }

    public int Created { get; private set; }
    public int ConnectAttempts { get; private set; }
    public int Disconnects { get; private set; }
    public bool Disposed { get; private set; }

    public IReadOnlyList<MqttMessage> Published { get { lock (_gate) return _published.ToArray(); } }
    public IReadOnlyList<MqttMessage> Wills { get { lock (_gate) return _wills.ToArray(); } }
    public IReadOnlyList<(string Topic, int Qos)> Subscriptions { get { lock (_gate) return _subscriptions.ToArray(); } }

    /// <summary>The topics published so far, in order.</summary>
    public IReadOnlyList<string> PublishedTopics => Published.Select(m => m.Topic).ToArray();

    public bool IsConnected => _isConnected;

    public event Action<string, string>? MessageReceived;

    public IMqttConnection Create(MqttConfiguration configuration)
    {
        Created++;
        return this;
    }

    public async Task ConnectAsync(MqttMessage will, CancellationToken cancellationToken)
    {
        ConnectAttempts++;
        lock (_gate) _wills.Add(will);
        if (OnConnect is { } onConnect) await onConnect(cancellationToken);
        _isConnected = true;
    }

    public Task PublishAsync(MqttMessage message, CancellationToken cancellationToken)
    {
        if (PublishFailure is { } failure) throw failure;
        if (_isConnected is false) throw new InvalidOperationException("not connected");
        lock (_gate) _published.Add(message);
        return Task.CompletedTask;
    }

    public Task SubscribeAsync(string topic, int qos, CancellationToken cancellationToken)
    {
        lock (_gate) _subscriptions.Add((topic, qos));
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (_isConnected) Disconnects++;
        _isConnected = false;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    /// <summary>The broker goes away without a word.</summary>
    public void Drop() => _isConnected = false;

    /// <summary>A message arrives on a subscribed topic.</summary>
    public void Receive(string topic, string payload) => MessageReceived?.Invoke(topic, payload);

    public void ClearPublished()
    {
        lock (_gate) _published.Clear();
    }
}
