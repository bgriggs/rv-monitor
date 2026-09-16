using System.Text.Json;
using Microsoft.Extensions.Options;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Sources.Victron;

/// <summary>
/// Fills the cache from the captured Cerbo snapshot so the UI can be built and reviewed away from the RV.
/// The file holds already-unwrapped values (<c>"N/&lt;portal&gt;/path": value</c>), not <c>{"value":…}</c>
/// payloads, so it is loaded directly rather than through the MQTT path.
/// </summary>
public sealed class MockVictronLoader(
    IOptions<SourcesOptions> options,
    VictronCache cache,
    SourceStatusTracker tracker,
    IHostEnvironment environment,
    ILogger<MockVictronLoader> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Load();

        // Keep the source looking alive, or the mock dashboard ages into "stale" half a minute in and the
        // online-state UI can never be reviewed away from the RV.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (!stoppingToken.IsCancellationRequested)
        {
            tracker.MessageReceived(SourceKeys.Victron);
            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void Load()
    {
        var configured = options.Value.MockTopicsPath;
        var path = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(environment.ContentRootPath, configured);

        if (!File.Exists(path))
        {
            // Try the repo root too, so `dotnet run` from the project folder still finds it.
            var fallback = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "..", configured));
            if (File.Exists(fallback))
            {
                path = fallback;
            }
            else
            {
                logger.LogWarning(
                    "Mock mode: no topic snapshot at {Path} or {Fallback}; the dashboard will be empty",
                    path, fallback);
                return;
            }
        }

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.TryGetProperty("portalId", out var portal) && portal.GetString() is { } id)
        {
            cache.SetPortalId(id);
        }

        var loaded = 0;
        if (document.RootElement.TryGetProperty("topics", out var topics))
        {
            foreach (var topic in topics.EnumerateObject())
            {
                var parts = topic.Name.Split('/', 3);
                if (parts.Length < 3 || parts[0] is not "N")
                {
                    continue;
                }

                cache.Set(parts[2], topic.Value.ValueKind == JsonValueKind.Null ? null : topic.Value.Clone());
                loaded++;
            }
        }

        tracker.SetConnected(SourceKeys.Victron, true);
        tracker.MessageReceived(SourceKeys.Victron);
        logger.LogInformation("Mock mode: loaded {Count} Cerbo topics from {Path}", loaded, path);
    }
}
