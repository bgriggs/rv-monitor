using Microsoft.Extensions.Time.Testing;
using RvMonitor.Server.Panel;

namespace RvMonitor.Tests;

/// <summary>
/// The ledger decides whether a freeze alarm at 2 am reaches anybody. The two ways it can fail are equally
/// bad and pull in opposite directions: announce a condition repeatedly and the panel gets switched off
/// before the night that matters; treat an undelivered alarm as delivered and the tanks freeze in silence.
/// </summary>
public class PanelWakeLedgerTests
{
    private static readonly PanelAlarm Bay = new("bay-freezing", "freeze", "Tank bay is 30 °F", "The tank bay is freezing.");
    private static readonly PanelAlarm Pump = new("pump-failsafe", "fuel", "Fail-safe latched", "The fuel pump fail-safe has latched.");

    private static readonly IReadOnlySet<string> Everything =
        new HashSet<string> { "bay-freezing", "pump-failsafe" };

    private static (PanelWakeLedger Ledger, FakeTimeProvider Time) Create()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 14, 2, 10, 0, TimeSpan.Zero));
        return (new PanelWakeLedger(time), time);
    }

    [Fact]
    public void A_new_alarm_is_due_at_once()
    {
        var (ledger, _) = Create();

        Assert.Equal([Bay], ledger.DueNow([Bay], Everything));
    }

    [Fact]
    public void A_delivered_alarm_is_not_sent_again()
    {
        var (ledger, time) = Create();
        ledger.DueNow([Bay], Everything);
        ledger.Delivered(Bay);

        time.Advance(TimeSpan.FromHours(3));

        Assert.Empty(ledger.DueNow([Bay], Everything));
    }

    [Fact]
    public void An_undelivered_alarm_is_retried_on_a_widening_backoff()
    {
        var (ledger, time) = Create();

        // The tablet is unplugged. Nobody has been told, so this must not be treated as announced.
        ledger.DueNow([Bay], Everything);
        Assert.Equal(TimeSpan.FromSeconds(30), ledger.Failed(Bay));

        time.Advance(TimeSpan.FromSeconds(29));
        Assert.Empty(ledger.DueNow([Bay], Everything));

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal([Bay], ledger.DueNow([Bay], Everything));
        Assert.Equal(TimeSpan.FromMinutes(2), ledger.Failed(Bay));

        time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal([Bay], ledger.DueNow([Bay], Everything));
        Assert.Equal(TimeSpan.FromMinutes(5), ledger.Failed(Bay));
    }

    [Fact]
    public void The_backoff_settles_rather_than_growing_without_limit()
    {
        var (ledger, time) = Create();
        ledger.DueNow([Bay], Everything);

        for (var i = 0; i < 10; i++)
        {
            ledger.Failed(Bay);
            time.Advance(TimeSpan.FromHours(1));
            ledger.DueNow([Bay], Everything);
        }

        // A tablet that is switched off costs one attempt a quarter hour, forever, and no more.
        Assert.Equal(TimeSpan.FromMinutes(15), ledger.Failed(Bay));
    }

    [Fact]
    public void A_retry_that_gets_through_stops_the_retries()
    {
        var (ledger, time) = Create();
        ledger.DueNow([Bay], Everything);
        ledger.Failed(Bay);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([Bay], ledger.DueNow([Bay], Everything));
        ledger.Delivered(Bay);

        time.Advance(TimeSpan.FromHours(1));
        Assert.Empty(ledger.DueNow([Bay], Everything));
    }

    [Fact]
    public void A_source_going_stale_does_not_clear_a_standing_alarm()
    {
        var (ledger, time) = Create();
        ledger.DueNow([Bay], Everything);
        ledger.Delivered(Bay);

        // The tank controller misses two publishes — 150 s of silence is enough — so the bay temperature
        // cannot be judged at all. That is not the same as the bay having warmed up.
        var nothingKnowable = new HashSet<string>();
        Assert.Empty(ledger.DueNow([], nothingKnowable));
        Assert.Contains("bay-freezing", ledger.Standing);

        // It comes back still freezing. Nobody should be woken a second time for the same freeze.
        time.Advance(TimeSpan.FromMinutes(3));
        Assert.Empty(ledger.DueNow([Bay], Everything));
    }

    [Fact]
    public void A_condition_that_genuinely_clears_re_arms()
    {
        var (ledger, _) = Create();
        ledger.DueNow([Bay], Everything);
        ledger.Delivered(Bay);

        // Source online, condition gone: the bay really did warm up.
        Assert.Empty(ledger.DueNow([], Everything));
        Assert.DoesNotContain("bay-freezing", ledger.Standing);

        // So a fresh freeze later is a fresh alarm.
        Assert.Equal([Bay], ledger.DueNow([Bay], Everything));
    }

    [Fact]
    public void Alarms_are_tracked_apart_from_one_another()
    {
        var (ledger, _) = Create();

        ledger.DueNow([Bay, Pump], Everything);
        ledger.Delivered(Bay);
        ledger.Failed(Pump);

        // The bay is done; the pump still owes a retry, and one does not mask the other.
        var due = ledger.DueNow([Bay, Pump], Everything);
        Assert.Empty(due);
        Assert.Contains("bay-freezing", ledger.Standing);
        Assert.Contains("pump-failsafe", ledger.Standing);
    }

    [Fact]
    public void The_first_attempt_is_distinguishable_from_a_retry()
    {
        var (ledger, _) = Create();
        ledger.DueNow([Bay], Everything);

        Assert.True(ledger.IsFirstAttempt(Bay));
        ledger.Failed(Bay);
        Assert.False(ledger.IsFirstAttempt(Bay));
    }
}
