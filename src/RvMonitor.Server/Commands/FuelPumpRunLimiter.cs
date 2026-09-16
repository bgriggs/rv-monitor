using Microsoft.Extensions.Options;
using RvMonitor.Server.Options;
using RvMonitor.Server.Sources.Controllers;

namespace RvMonitor.Server.Commands;

/// <summary>
/// Ends a manual pump run the dashboard started, once it reaches its limit. The controller latches a
/// fail-safe at four minutes that only a physical power cycle in the RV clears, so the run has to end well
/// before that — and it cannot be left to the browser, which may have been closed the moment after the
/// button was pressed.
/// <para>
/// It keeps sending OFF every second until it sees the pump actually stop: a single attempt can be lost,
/// the pump acknowledges nothing, and there is only about 90 seconds of headroom.
/// </para>
/// <para>
/// Only runs the dashboard started are policed. Someone working the pump from the controller's own page is
/// not ours to interrupt; the firmware's own fail-safe still covers them.
/// </para>
/// </summary>
public sealed class FuelPumpRunLimiter(
    CommandService commands,
    FuelPumpSource fuelPump,
    IOptions<SourcesOptions> options,
    TimeProvider time,
    ILogger<FuelPumpRunLimiter> logger) : BackgroundService
{
    private int _offAttempts;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The fuel pump run limiter failed a check");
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

    /// <summary>
    /// A restart must not orphan a run we started, so the pump is told to stop on the way out. This runs
    /// with its own token: the one that stopped the service is already cancelled.
    /// </summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (commands.ManualRun is { } run && fuelPump.Reading is { Status.PumpOn: true })
        {
            logger.LogInformation("Shutting down with a dashboard-started pump run in progress; turning the pump off");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await commands.ForcePumpOffAsync(timeout.Token);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not turn the pump off while shutting down");
            }

            commands.DisarmManualRun(run);
        }

        await base.StopAsync(cancellationToken);
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (commands.ManualRun is not { } run)
        {
            _offAttempts = 0;
            return;
        }

        var reading = fuelPump.Reading;
        if (reading is { Status.PumpOn: false })
        {
            // Seen stopped — by us, by the controller, or by a person. Only then is it no longer ours.
            if (_offAttempts > 0)
            {
                logger.LogInformation("The pump is off after {Attempts} attempt(s)", _offAttempts);
            }

            _offAttempts = 0;
            commands.DisarmManualRun(run);
            return;
        }

        var limit = TimeSpan.FromSeconds(options.Value.FuelPump.ManualRunLimitSecs);
        if (Elapsed(run, reading) < limit)
        {
            return;
        }

        // Keep going until the pump reports off: silence is not consent, and the latch is 90 s away.
        _offAttempts++;
        if (_offAttempts == 1)
        {
            logger.LogInformation(
                "Manual pump run reached its {Seconds}s limit; turning the pump off",
                options.Value.FuelPump.ManualRunLimitSecs);
        }
        else if (_offAttempts % 10 == 0)
        {
            logger.LogWarning("The pump has not reported off after {Attempts} OFF commands", _offAttempts);
        }

        await commands.ForcePumpOffAsync(cancellationToken);
    }

    /// <summary>
    /// How long the relay has been closed, as far as anyone can tell. The pump's own observed run time
    /// wins when it is known, because a manual ON pressed during an automatic fill inherits that fill's
    /// four-minute clock — timing from our own command would plan the stop after the latch.
    /// </summary>
    private TimeSpan Elapsed(ManualPumpRun run, FuelPumpReading? reading)
    {
        var sinceArmed = time.GetUtcNow() - run.ArmedAt;
        var observed = reading?.PumpOnSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
        return observed > sinceArmed ? observed : sinceArmed;
    }
}
