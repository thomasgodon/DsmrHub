using MediatR;
using Microsoft.Extensions.Logging;

namespace DsmrHub.Application.Telegrams;

/// <summary>
/// Hands a notification to every handler in registration order, each in its own <c>try</c>/<c>catch</c>,
/// so an output that throws never keeps the reading from the outputs registered after it. MediatR's
/// default publisher stops at the first exception.
/// This isolates failures, not slowness: a handler that awaits slow I/O still delays the ones after it.
/// </summary>
internal sealed class IsolatingNotificationPublisher : INotificationPublisher
{
    private readonly ILogger<IsolatingNotificationPublisher> _logger;

    public IsolatingNotificationPublisher(ILogger<IsolatingNotificationPublisher> logger)
    {
        _logger = logger;
    }

    public async Task Publish(
        IEnumerable<NotificationHandlerExecutor> handlerExecutors,
        INotification notification,
        CancellationToken cancellationToken)
    {
        foreach (var handler in handlerExecutors)
        {
            try
            {
                await handler.HandlerCallback(notification, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The host is stopping: not a failure, and the remaining handlers would be cancelled too.
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{handler} failed: {message}", handler.HandlerInstance.GetType().Name, ex.Message);
            }
        }
    }
}
