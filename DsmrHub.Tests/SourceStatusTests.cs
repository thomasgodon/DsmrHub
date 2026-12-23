using System.Text.Json;
using DsmrHub.Application;
using DsmrHub.Application.Abstractions;
using DsmrHub.Application.Dashboard;
using DsmrHub.Application.Health;
using DsmrHub.Infrastructure;
using DsmrHub.Infrastructure.Dsmr;
using DsmrHub.Infrastructure.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>
/// What the telegram source tells the dashboard: whether the hub holds it. No serial device is needed:
/// the serial source is only asked before it started and with a port that does not exist.
/// </summary>
public class SourceStatusTests
{
    /// <summary>A port name no machine has: opening it fails at once.</summary>
    private const string NoSuchPort = "dsmrhub-test-no-such-port";

    /// <summary>Takes the telegrams and says when the first one came.</summary>
    private sealed class RecordingIngestion : ITelegramIngestionService
    {
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task FirstTelegram => _first.Task;

        public Task IngestAsync(string rawTelegram, CancellationToken cancellationToken)
        {
            _first.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private static SerialMeterReadingSource Serial(RecordingLogger<SerialMeterReadingSource>? logger = null) => new(
        logger ?? new RecordingLogger<SerialMeterReadingSource>(),
        new RecordingIngestion(),
        Microsoft.Extensions.Options.Options.Create(new DsmrOptions
        {
            ComPort = NoSuchPort,
            BaudRate = 115200,
            DataBits = 8,
            StopBits = 1,
            Parity = 0,
        }),
        new HubHeartbeat(TimeProvider.System));

    [Fact]
    public void Serial_BeforeItStarted_IsNotConnected()
    {
        var status = Serial().GetStatus();

        Assert.Equal("Serial", status.Name);
        Assert.False(status.Connected);
    }

    [Fact]
    public async Task Serial_WithAPortThatCannotBeOpened_StaysNotConnected()
    {
        var logger = new RecordingLogger<SerialMeterReadingSource>();
        var source = Serial(logger);
        using var stop = new CancellationTokenSource();

        var running = source.StartAsync(stop.Token);

        // The failed open is logged as an error, after which the source waits to try again.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (logger.Messages(LogLevel.Error).Any() is false && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.NotEmpty(logger.Messages(LogLevel.Error));
        Assert.False(source.GetStatus().Connected);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.False(source.GetStatus().Connected);
    }

    [Fact]
    public void Serial_TheStatus_NeverCarriesTheDevicePath()
    {
        var json = JsonSerializer.Serialize(new { source = Serial().GetStatus() }, JsonSerializerOptions.Web);

        Assert.Equal("{\"source\":{\"name\":\"Serial\",\"connected\":false}}", json);
        Assert.DoesNotContain(NoSuchPort, json);
    }

    [Fact]
    public async Task Simulator_IsConnected_WhileItRuns()
    {
        var ingestion = new RecordingIngestion();
        var source = new SimulatedMeterReadingSource(
            new RecordingLogger<SimulatedMeterReadingSource>(),
            ingestion,
            Microsoft.Extensions.Options.Options.Create(new DsmrOptions { UseSimulator = true, SimulationRateInSeconds = 1 }),
            new HubHeartbeat(TimeProvider.System));

        Assert.Equal(new SourceStatus("Simulator", false), source.GetStatus());

        using var stop = new CancellationTokenSource();
        var running = source.StartAsync(stop.Token);
        await ingestion.FirstTelegram.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new SourceStatus("Simulator", true), source.GetStatus());

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        Assert.Equal(new SourceStatus("Simulator", false), source.GetStatus());
    }

    [Theory]
    [InlineData("true", "Simulator")]
    [InlineData("false", "Serial")]
    public void TheSourceThatIsConfigured_IsTheOneThatAnswersTheDashboard(string useSimulator, string expectedName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DsmrOptions:UseSimulator"] = useSimulator,
                ["DsmrOptions:ComPort"] = NoSuchPort,
                ["DsmrOptions:BaudRate"] = "115200",
                ["DsmrOptions:DataBits"] = "8",
                ["DsmrOptions:StopBits"] = "1",
                ["DsmrOptions:Parity"] = "0",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        var status = provider.GetRequiredService<ISourceStatusProvider>();

        // One object: the source the worker drives is the one that says whether it is connected.
        Assert.Same(provider.GetRequiredService<IMeterReadingSource>(), status);
        Assert.Equal(new SourceStatus(expectedName, false), status.GetStatus());
    }
}
