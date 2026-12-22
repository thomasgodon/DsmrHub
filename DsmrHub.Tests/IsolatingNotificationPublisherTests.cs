using DsmrHub.Application;
using DsmrHub.Application.Telegrams;
using DsmrHub.Domain;
using DsmrHub.Domain.Events;
using DsmrHub.Domain.ValueObjects;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DsmrHub.Tests;

public class IsolatingNotificationPublisherTests
{
    private static readonly MeterReadingReceived Notification =
        new(new MeterReading(null, null, null, ElectricityReading.Empty, GasReading.Empty));

    private sealed class FirstHandler(List<string> calls) : INotificationHandler<MeterReadingReceived>
    {
        public Task Handle(MeterReadingReceived notification, CancellationToken cancellationToken)
        {
            calls.Add("first");
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingHandler(List<string> calls) : INotificationHandler<MeterReadingReceived>
    {
        public Task Handle(MeterReadingReceived notification, CancellationToken cancellationToken)
        {
            calls.Add("throwing");
            throw new InvalidOperationException("broker unreachable");
        }
    }

    private sealed class ThirdHandler(List<string> calls) : INotificationHandler<MeterReadingReceived>
    {
        public Task Handle(MeterReadingReceived notification, CancellationToken cancellationToken)
        {
            calls.Add("third");
            return Task.CompletedTask;
        }
    }

    private sealed class CancelledHandler(List<string> calls) : INotificationHandler<MeterReadingReceived>
    {
        public Task Handle(MeterReadingReceived notification, CancellationToken cancellationToken)
        {
            calls.Add("cancelled");
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }

    private static NotificationHandlerExecutor Executor(INotificationHandler<MeterReadingReceived> handler) =>
        new(handler, (notification, token) => handler.Handle((MeterReadingReceived)notification, token));

    [Fact]
    public async Task ThrowingHandler_DoesNotStopTheOthers_AndIsLoggedOnce()
    {
        var calls = new List<string>();
        var logger = new RecordingLogger<IsolatingNotificationPublisher>();
        var publisher = new IsolatingNotificationPublisher(logger);

        await publisher.Publish(
            [Executor(new FirstHandler(calls)), Executor(new ThrowingHandler(calls)), Executor(new ThirdHandler(calls))],
            Notification,
            CancellationToken.None);

        Assert.Equal(["first", "throwing", "third"], calls);

        var error = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, error.Level);
        Assert.Contains(nameof(ThrowingHandler), error.Message);
        Assert.Contains("broker unreachable", error.Message);
        Assert.IsType<InvalidOperationException>(error.Exception);
    }

    [Fact]
    public async Task CancellationAtShutdown_IsNotLoggedAsAnError()
    {
        var calls = new List<string>();
        var logger = new RecordingLogger<IsolatingNotificationPublisher>();
        var publisher = new IsolatingNotificationPublisher(logger);
        using var stopping = new CancellationTokenSource();
        await stopping.CancelAsync();

        await publisher.Publish(
            [Executor(new CancelledHandler(calls)), Executor(new ThirdHandler(calls))],
            Notification,
            stopping.Token);

        Assert.Equal(["cancelled"], calls);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task Mediator_UsesTheIsolatingPublisher()
    {
        // Through the real MediatR pipeline, wired exactly as the host wires it.
        var calls = new List<string>();
        var logger = new RecordingLogger<IsolatingNotificationPublisher>();

        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILogger<IsolatingNotificationPublisher>>(logger);
        services.AddApplication();
        services.AddSingleton<INotificationHandler<MeterReadingReceived>>(new FirstHandler(calls));
        services.AddSingleton<INotificationHandler<MeterReadingReceived>>(new ThrowingHandler(calls));
        services.AddSingleton<INotificationHandler<MeterReadingReceived>>(new ThirdHandler(calls));

        await using var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<IPublisher>().Publish(Notification);

        Assert.Equal(["first", "throwing", "third"], calls);
        Assert.Single(logger.Messages(LogLevel.Error));
    }
}
