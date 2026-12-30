using Microsoft.Extensions.Options;
using RvMonitor.Server.Options;
using RvMonitor.Server.State;

namespace RvMonitor.Server.Panel;

/// <summary>
/// Watches the composed state for the handful of conditions worth waking the wall tablet for, and wakes it
/// once it has actually got through.
///
/// Once, deliberately. A freeze alarm that re-announced itself every thirty seconds would be turned off
/// inside a week, and then it would not be there on the night it mattered. An alarm re-arms only after it
/// has cleared, which for temperatures means recovering past <see cref="PanelOptions.ClearMarginF"/>.
///
/// But "wake once" must not become "try once". The tablet is expected to be unreachable a good deal of the
/// time, and an alarm announced to nobody has not been announced — so <see cref="PanelWakeLedger"/> retries
/// a failed wake on a widening backoff for as long as the condition stands.
/// </summary>
public sealed class PanelWakeService(
    StateBroadcaster broadcaster,
    FullyKioskClient panel,
    PanelWakeStore store,
    TimeProvider time,
    IOptions<PanelOptions> options,
    ILogger<PanelWakeService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long to keep trying to refresh the panel after startup. Long enough to cover the tablet still
    /// booting when the whole RV is powered up, short enough that it stops rather than nagging a tablet
    /// that is not there.
    /// </summary>
    private static readonly TimeSpan RefreshWindow = TimeSpan.FromMinutes(2);

    private readonly PanelWakeLedger _ledger = new(time);

    private DateTimeOffset _refreshUntil;
    private bool _refreshed;

    /// <summary>What was last written, so an unchanged set is not rewritten every five seconds.</summary>
    private string _saved = "";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.Password))
        {
            // Better to say so once at startup than to fail silently on the night something goes wrong.
            logger.LogError("The wall panel is enabled but has no Host or Password configured; it will not be woken");
            return;
        }

        logger.LogInformation("Wall panel wake-ups enabled for {Host}:{Port}", settings.Host, settings.Port);
        _refreshUntil = time.GetUtcNow() + RefreshWindow;

        // What a previous run said RECENTLY, so a deploy does not say it all again. Only recently, and in
        // both directions so a clock that jumped cannot pin an entry: a delivery honored forever could
        // silence a real alarm — see PanelWakeLedger.Restore.
        var restored = PanelWakeStore.Recent(
            store.Load(),
            time.GetUtcNow(),
            TimeSpan.FromHours(Math.Max(0, settings.RestoreWindowHours)));
        _ledger.Restore(restored.Select(entry => KeyValuePair.Create(entry.Key, entry.At)));
        _saved = Key(_ledger.DeliveredAt);

        using var timer = new PeriodicTimer(Interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAsync(settings, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to check the wall panel alarms");
            }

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

    private async Task CheckAsync(PanelOptions settings, CancellationToken stoppingToken)
    {
        await RefreshOnceAsync(stoppingToken);

        var state = broadcaster.Current;
        if (state is null)
        {
            return;
        }

        var standing = PanelAlarms.Standing(state, settings, _ledger.Standing);

        foreach (var alarm in _ledger.DueNow(standing, PanelAlarms.Knowable(state, settings)))
        {
            if (_ledger.IsFirstAttempt(alarm))
            {
                logger.LogWarning("Waking the wall panel: {Headline}", alarm.Headline);
            }

            if (await panel.WakeAsync(alarm, stoppingToken))
            {
                _ledger.Delivered(alarm);
                continue;
            }

            var wait = _ledger.Failed(alarm);
            logger.LogWarning("The wall panel did not take {Key}; retrying in {Wait}", alarm.Key, wait);
        }

        // After the sends, so a delivery is only recorded once the tablet has actually taken it, and after
        // the clears, so an alarm that ended while nothing was watching does not linger in the file.
        // Only marked saved once it really is, so a write that failed is tried again on the next tick
        // rather than waiting for the set to change.
        var current = Key(_ledger.DeliveredAt);
        if (current != _saved
            && store.Save(_ledger.DeliveredAt.Select(pair => new DeliveredAlarm(pair.Key, pair.Value)).ToArray()))
        {
            _saved = current;
        }
    }

    /// <summary>Order-independent, so the same set never looks like a change worth writing.</summary>
    private static string Key(IReadOnlyDictionary<string, DateTimeOffset> delivered) =>
        string.Join('|', delivered.Keys.OrderBy(key => key, StringComparer.Ordinal));

    /// <summary>
    /// Pulls the tablet onto this build, once, shortly after startup. A deploy restarts this process, so
    /// this is what stops the panel running last month's bundle against this month's server.
    /// </summary>
    private async Task RefreshOnceAsync(CancellationToken stoppingToken)
    {
        if (_refreshed)
        {
            return;
        }

        if (time.GetUtcNow() >= _refreshUntil)
        {
            _refreshed = true;
            logger.LogWarning("Gave up refreshing the wall panel after startup; it will show this build once it reloads");
            return;
        }

        if (await panel.RefreshAsync(stoppingToken))
        {
            _refreshed = true;
            logger.LogInformation("Refreshed the wall panel onto this build");
        }
    }
}
