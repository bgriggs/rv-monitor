using Microsoft.Extensions.Time.Testing;
using RvMonitor.Server.Model;
using RvMonitor.Server.Sources;

namespace RvMonitor.Tests;

/// <summary>
/// Staleness is what keeps an old number from reading as a live one, so the windows matter as much as
/// the values themselves.
/// </summary>
public class SourceStatusTrackerTests
{
    private static (SourceStatusTracker Tracker, FakeTimeProvider Time) Create()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 9, 16, 4, 0, 0, TimeSpan.Zero));
        return (new SourceStatusTracker(time), time);
    }

    [Fact]
    public void A_source_we_have_never_heard_from_is_offline()
    {
        var (tracker, _) = Create();

        var health = tracker.Snapshot();

        Assert.All(health.Values, h => Assert.Equal(SourceHealth.Offline, h.Status));
        Assert.Equal(5, health.Count);
    }

    [Fact]
    public void Connected_but_silent_is_stale_not_online()
    {
        var (tracker, _) = Create();

        tracker.SetConnected(SourceKeys.Victron, true);

        // A connection proves the broker is there, not that the Cerbo is talking.
        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.Victron].Status);
    }

    [Fact]
    public void A_fresh_message_is_online()
    {
        var (tracker, _) = Create();

        tracker.MessageReceived(SourceKeys.Victron);

        Assert.Equal(SourceHealth.Online, tracker.Snapshot()[SourceKeys.Victron].Status);
    }

    [Fact]
    public void Victron_goes_stale_after_thirty_seconds()
    {
        var (tracker, time) = Create();
        tracker.MessageReceived(SourceKeys.Victron);

        time.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(SourceHealth.Online, tracker.Snapshot()[SourceKeys.Victron].Status);

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.Victron].Status);
    }

    [Fact]
    public void The_freeze_controllers_get_a_hundred_and_fifty_seconds()
    {
        var (tracker, time) = Create();
        var now = time.GetUtcNow();
        tracker.StatusReceived(SourceKeys.Circulate, now, retained: false);
        tracker.StatusReceived(SourceKeys.TankHeat, now, retained: false);

        // They publish every 60 s, so two missed reports is the signal.
        time.Advance(TimeSpan.FromSeconds(149));
        Assert.Equal(SourceHealth.Online, tracker.Snapshot()[SourceKeys.Circulate].Status);
        Assert.Equal(SourceHealth.Online, tracker.Snapshot()[SourceKeys.TankHeat].Status);

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.Circulate].Status);
    }

    [Fact]
    public void A_retained_status_is_only_as_fresh_as_its_own_timestamp()
    {
        var (tracker, time) = Create();

        // Retained messages arrive the instant we subscribe, however old they are. A controller that died
        // an hour ago must not read as live just because its last publish is still on the broker.
        tracker.StatusReceived(SourceKeys.Circulate, time.GetUtcNow().AddHours(-1), retained: true);

        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.Circulate].Status);
    }

    [Fact]
    public void A_live_status_is_fresh_even_when_the_device_clock_is_hours_behind()
    {
        var (tracker, time) = Create();

        // The Pis have no real-time clock and come up hours behind after a power cut. We watched this
        // message arrive, so it is proof of life — and its controls must not be disabled over a clock.
        tracker.StatusReceived(SourceKeys.Circulate, time.GetUtcNow().AddHours(-6), retained: false);

        Assert.Equal(SourceHealth.Online, tracker.Snapshot()[SourceKeys.Circulate].Status);
    }

    [Fact]
    public void A_live_status_refreshes_a_source_that_a_retained_one_left_stale()
    {
        var (tracker, time) = Create();
        tracker.StatusReceived(SourceKeys.TankHeat, time.GetUtcNow().AddHours(-1), retained: true);
        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.TankHeat].Status);

        time.Advance(TimeSpan.FromSeconds(30));
        tracker.StatusReceived(SourceKeys.TankHeat, time.GetUtcNow().AddHours(-1), retained: false);

        Assert.Equal(SourceHealth.Online, tracker.Snapshot()[SourceKeys.TankHeat].Status);
    }

    [Fact]
    public void A_retained_status_from_a_clock_running_fast_cannot_hold_a_source_online()
    {
        var (tracker, time) = Create();
        tracker.StatusReceived(SourceKeys.TankHeat, time.GetUtcNow().AddHours(2), retained: true);

        time.Advance(TimeSpan.FromSeconds(200));

        // The future timestamp is clamped to now on arrival, so it still ages out normally.
        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.TankHeat].Status);
    }

    [Fact]
    public void Availability_alone_is_not_proof_of_life()
    {
        var (tracker, _) = Create();

        // The retained "online" outlives a service that died without its last will registering.
        tracker.SetAvailable(SourceKeys.DieselHeater, true);
        tracker.MessageReceived(SourceKeys.DieselHeater);

        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.DieselHeater].Status);
    }

    [Fact]
    public void Reconnecting_does_not_resurrect_the_freshness_from_before_the_outage()
    {
        var (tracker, time) = Create();
        tracker.MessageReceived(SourceKeys.Victron);

        time.Advance(TimeSpan.FromSeconds(5));
        tracker.SetConnected(SourceKeys.Victron, false);
        time.Advance(TimeSpan.FromSeconds(10));
        tracker.SetConnected(SourceKeys.Victron, true);

        // Connected again, but the Cerbo has not said anything since: those are pre-outage values, and
        // showing them as online is exactly how an old number reads as a live one.
        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.Victron].Status);

        tracker.MessageReceived(SourceKeys.Victron);
        Assert.Equal(SourceHealth.Online, tracker.Snapshot()[SourceKeys.Victron].Status);
    }

    [Fact]
    public void The_fuel_pump_goes_stale_at_fifteen_seconds_and_offline_at_sixty()
    {
        var (tracker, time) = Create();
        tracker.MessageReceived(SourceKeys.FuelPump);

        // It publishes at 1 Hz but can stall around 10 s while a client hogs it.
        time.Advance(TimeSpan.FromSeconds(16));
        Assert.Equal(SourceHealth.Stale, tracker.Snapshot()[SourceKeys.FuelPump].Status);

        time.Advance(TimeSpan.FromSeconds(50));
        Assert.Equal(SourceHealth.Offline, tracker.Snapshot()[SourceKeys.FuelPump].Status);
    }

    [Fact]
    public void An_offline_availability_beats_a_recent_message()
    {
        var (tracker, _) = Create();
        tracker.MessageReceived(SourceKeys.DieselHeater);

        // The service publishes "offline" as its last will; a retained status from before that must not
        // keep reading as live.
        tracker.SetAvailable(SourceKeys.DieselHeater, false);

        Assert.Equal(SourceHealth.Offline, tracker.Snapshot()[SourceKeys.DieselHeater].Status);
    }

    [Fact]
    public void Losing_the_connection_is_offline_however_fresh_the_last_message_was()
    {
        var (tracker, _) = Create();
        tracker.MessageReceived(SourceKeys.Circulate);

        tracker.SetConnected(SourceKeys.Circulate, false);

        Assert.Equal(SourceHealth.Offline, tracker.Snapshot()[SourceKeys.Circulate].Status);
    }

    [Fact]
    public void Health_carries_the_design_names_for_every_source()
    {
        var (tracker, _) = Create();

        var health = tracker.Snapshot();

        Assert.Equal("Victron system", health[SourceKeys.Victron].Name);
        Assert.Equal("Diesel heater manager", health[SourceKeys.DieselHeater].Name);
        Assert.Equal("Aux tank transfer pump", health[SourceKeys.FuelPump].Detail);
    }
}
