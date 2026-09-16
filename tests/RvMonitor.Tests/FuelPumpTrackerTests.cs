using Microsoft.Extensions.Time.Testing;
using RvMonitor.Server.Sources.Controllers;

namespace RvMonitor.Tests;

/// <summary>
/// The ESP32 sends no timestamps and nothing retained, so every "when" on the fuel screen is derived
/// here. Getting the run time wrong is what would let a manual run overshoot into the fail-safe latch,
/// which only a physical power cycle clears.
/// </summary>
public class FuelPumpTrackerTests
{
    private static FuelPumpStatusDto Status(double level = 80, bool on = false, string state = "IDLE", bool manual = false) =>
        new(level, 0.4, on, state, manual, false);

    private static (FuelPumpTracker Tracker, FakeTimeProvider Time) Create()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 9, 16, 4, 0, 0, TimeSpan.Zero));
        return (new FuelPumpTracker(time), time);
    }

    [Fact]
    public void Nothing_heard_yet_is_no_reading_at_all()
    {
        var (tracker, _) = Create();

        Assert.Null(tracker.Snapshot());
    }

    [Fact]
    public void The_level_is_smoothed_across_the_window()
    {
        var (tracker, time) = Create();

        foreach (var level in new[] { 90.0, 91.0, 92.0 })
        {
            tracker.Update(Status(level));
            time.Advance(TimeSpan.FromSeconds(1));
        }

        var reading = tracker.Snapshot()!;
        Assert.Equal(91.0, reading.SmoothedLevel, 1);
        // The raw sender stays available for anything that wants the unsmoothed figure.
        Assert.Equal(92.0, reading.Status.FuelLevel, 1);
    }

    [Fact]
    public void A_gap_starts_the_smoothing_over()
    {
        var (tracker, time) = Create();
        for (var i = 0; i < 10; i++)
        {
            tracker.Update(Status(91));
            time.Advance(TimeSpan.FromSeconds(1));
        }

        // The pump drops off the network, and someone drains the tank while it is away.
        time.Advance(TimeSpan.FromMinutes(10));
        tracker.Update(Status(30));

        // Averaging with pre-outage samples would report ~85 % for the next ten seconds.
        Assert.Equal(30, tracker.Snapshot()!.SmoothedLevel, 1);
    }

    [Fact]
    public void State_since_moves_only_when_the_state_changes()
    {
        var (tracker, time) = Create();
        tracker.Update(Status(state: "IDLE"));
        var first = tracker.Snapshot()!.StateSince;

        time.Advance(TimeSpan.FromSeconds(5));
        tracker.Update(Status(state: "IDLE"));
        Assert.Equal(first, tracker.Snapshot()!.StateSince);

        time.Advance(TimeSpan.FromSeconds(5));
        tracker.Update(Status(state: "PUMPING", on: true));
        Assert.Equal(time.GetUtcNow(), tracker.Snapshot()!.StateSince);
    }

    [Fact]
    public void A_pump_already_running_when_we_first_see_it_has_no_known_run_time()
    {
        var (tracker, time) = Create();

        // The dashboard restarted mid-run: we have no idea whether this started 10 s or 200 s ago, and
        // guessing from now could put the automatic OFF past the 240 s fail-safe latch.
        tracker.Update(Status(on: true, state: "MANUAL", manual: true));
        time.Advance(TimeSpan.FromSeconds(30));
        tracker.Update(Status(on: true, state: "MANUAL", manual: true));

        Assert.Null(tracker.Snapshot()!.PumpOnSeconds);
    }

    [Fact]
    public void A_run_we_watched_start_is_counted()
    {
        var (tracker, time) = Create();
        tracker.Update(Status(on: false));

        time.Advance(TimeSpan.FromSeconds(1));
        tracker.Update(Status(on: true, state: "MANUAL", manual: true));

        // The pump reports at 1 Hz; keep feeding it as the real one does.
        for (var i = 0; i < 42; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            tracker.Update(Status(on: true, state: "MANUAL", manual: true));
        }

        Assert.Equal(42, tracker.Snapshot()!.PumpOnSeconds);
    }

    [Fact]
    public void The_run_time_stops_counting_once_the_pump_goes_quiet()
    {
        var (tracker, time) = Create();
        tracker.Update(Status(on: false));
        time.Advance(TimeSpan.FromSeconds(1));
        tracker.Update(Status(on: true, state: "MANUAL", manual: true));

        // No status for 9 minutes: continuing to count would show "manual run 9 min" for a pump we have
        // not heard from at all.
        time.Advance(TimeSpan.FromMinutes(9));

        Assert.Null(tracker.Snapshot()!.PumpOnSeconds);
    }

    [Fact]
    public void Turning_off_clears_the_run()
    {
        var (tracker, time) = Create();
        tracker.Update(Status(on: false));
        time.Advance(TimeSpan.FromSeconds(1));
        tracker.Update(Status(on: true, state: "MANUAL", manual: true));
        time.Advance(TimeSpan.FromSeconds(20));
        tracker.Update(Status(on: false, state: "IDLE"));

        Assert.Null(tracker.Snapshot()!.PumpOnSeconds);
    }
}
