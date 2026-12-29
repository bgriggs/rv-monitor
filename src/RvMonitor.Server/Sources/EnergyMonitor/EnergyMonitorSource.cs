using System.Net.NetworkInformation;
using Microsoft.Extensions.Options;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Sources.EnergyMonitor;

/// <summary>
/// Watches whether the Emporia energy monitor is still on the network. Its stock firmware reports only to
/// Emporia's cloud and answers nothing locally but a ping, so a ping is the whole of what can be asked of
/// it. It is known to drop off the network and stay off until its power is cycled, which otherwise goes
/// unnoticed until someone wants the usage history and finds a hole in it.
/// <para>
/// Every reply counts as a message from the source, so silence ages it out through
/// <see cref="SourceStatusTracker"/> like any other, and once it has answered a lost ping or two raises
/// nothing. Until its first answer it is offline, as every source is.
/// </para>
/// </summary>
public class EnergyMonitorSource(
    SourceStatusTracker tracker,
    IOptions<SourcesOptions> options,
    TimeProvider time,
    ILogger<EnergyMonitorSource> logger) : BackgroundService
{
    private readonly EnergyMonitorOptions _options = options.Value.EnergyMonitor;

    private bool _loggedFailure;
    private bool _loggedOffline;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, _options.PingSeconds)), time);
        try
        {
            do
            {
                await CheckAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down, whichever way the ping in flight chose to end.
        }
    }

    /// <summary>One ping, and what it says about the device.</summary>
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        var answered = false;
        try
        {
            answered = await PingAsync(cancellationToken);
            _loggedFailure = false;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Not the device staying silent but this host failing to ask: no route, or a unit without
            // CAP_NET_RAW. The dashboard shows both as offline, so the reason goes in the journal.
            logger.Log(
                _loggedFailure ? LogLevel.Debug : LogLevel.Warning,
                ex, "{Source}: could not ping {Host}", SourceKeys.EnergyMonitor, _options.Host);
            _loggedFailure = true;
        }

        if (answered)
        {
            tracker.MessageReceived(SourceKeys.EnergyMonitor);
        }

        LogTransition();
    }

    protected virtual async Task<bool> PingAsync(CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(
            _options.Host,
            TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)),
            cancellationToken: cancellationToken);
        return reply.Status == IPStatus.Success;
    }

    /// <summary>Leaves a record in the journal of each time it dropped off and came back.</summary>
    private void LogTransition()
    {
        var offline = tracker.Snapshot()[SourceKeys.EnergyMonitor].Status == Model.SourceHealth.Offline;
        if (offline == _loggedOffline)
        {
            return;
        }

        _loggedOffline = offline;
        if (offline)
        {
            logger.LogWarning(
                "{Source}: {Host} is not answering; last heard {LastHeard}",
                SourceKeys.EnergyMonitor,
                _options.Host,
                tracker.LastMessageAt(SourceKeys.EnergyMonitor)?.ToString("u") ?? "never, since this service started");
        }
        else
        {
            logger.LogInformation("{Source}: {Host} is answering again", SourceKeys.EnergyMonitor, _options.Host);
        }
    }
}
