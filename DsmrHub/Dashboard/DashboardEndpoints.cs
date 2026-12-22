using DsmrHub.Application.Dashboard;
using System.Text;

namespace DsmrHub.Dashboard;

public static class DashboardEndpoints
{
    /// <summary>
    /// Serves the single-page dashboard (wwwroot/index.html), a Server-Sent Events stream that pushes
    /// the latest <see cref="DashboardSnapshot"/> JSON to connected browsers on every reading, and
    /// <c>/api/status</c> with the state of the outputs.
    /// </summary>
    public static WebApplication MapDashboard(this WebApplication app)
    {
        // Static page: "/" -> wwwroot/index.html.
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/events", async (HttpContext context, IMeterSnapshotBroadcaster broadcaster, CancellationToken cancellationToken) =>
        {
            context.Response.Headers.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.Connection = "keep-alive";

            // Flush headers + an SSE comment immediately so the connection opens (and the browser's
            // EventSource fires `onopen`) even before the first snapshot has been published.
            await context.Response.WriteAsync(": connected\n\n", cancellationToken);
            await context.Response.Body.FlushAsync(cancellationToken);

            var (reader, subscription) = broadcaster.Subscribe();
            using (subscription)
            {
                // Send the most recent snapshot immediately so a fresh connection isn't blank.
                if (broadcaster.Latest is { } latest)
                    await WriteEventAsync(context, latest, cancellationToken);

                try
                {
                    await foreach (var json in reader.ReadAllAsync(cancellationToken))
                        await WriteEventAsync(context, json, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    // Client disconnected — normal SSE teardown.
                }
            }
        });

        // How the outputs are doing (today: MQTT). Asked by the page every few seconds, because snapshots
        // only arrive with a telegram and this must stay correct while the meter is silent.
        // Carries host and port, never a user name or a password.
        app.MapGet("/api/status", (HttpContext context, IEnumerable<IOutputStatusProvider> outputs) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { outputs = outputs.Select(output => output.GetStatus()) });
        });

        return app;
    }

    private static async Task WriteEventAsync(HttpContext context, string json, CancellationToken cancellationToken)
    {
        // Snapshot JSON is single-line (no indentation), so a single data: frame is safe.
        var frame = Encoding.UTF8.GetBytes($"data: {json}\n\n");
        await context.Response.Body.WriteAsync(frame, cancellationToken);
        await context.Response.Body.FlushAsync(cancellationToken);
    }
}
