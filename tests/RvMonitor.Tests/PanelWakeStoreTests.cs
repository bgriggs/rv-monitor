using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using RvMonitor.Server.Options;
using RvMonitor.Server.Panel;

namespace RvMonitor.Tests;

/// <summary>
/// Carrying delivered alarms across a restart. A deploy restarts the dashboard, and without this every
/// condition still standing is announced again, out loud — which is how a deploy at 11:50 pm woke the RV
/// to say the starter battery was flat, as it has read for weeks.
///
/// Two things matter more than that convenience. A saved record must never silence a real alarm, which is
/// the worse failure by far; and none of the file handling may stop an alarm going out.
/// </summary>
public class PanelWakeStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 3, 14, 2, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromHours(12);

    private static readonly PanelAlarm Bay =
        new("bay-freezing", "freeze", "Tank bay is 22 °F", "The tank bay is freezing.");

    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "rv-monitor-tests", Guid.NewGuid().ToString("N"));

    private PanelWakeStore Store(string? file = null) => new(
        Microsoft.Extensions.Options.Options.Create(new PanelOptions
        {
            StateFile = file ?? Path.Combine(_directory, "panel-wake.json"),
        }),
        NullLogger<PanelWakeStore>.Instance);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch
        {
            // A temp folder we could not remove is not a test failure.
        }
    }

    // ── The guard against silencing ──────────────────────────────────────────

    [Fact]
    public void An_old_delivery_does_not_silence_a_real_freeze_months_later()
    {
        // January: the bay froze and the panel was told. Then the Tanks sensor failed, so the bay was no
        // longer knowable and the delivery could never clear in the ordinary way. Restart after restart
        // carried it forward. March: the sensor is mended and the bay is genuinely freezing again.
        var saved = new[] { new DeliveredAlarm("bay-freezing", new DateTimeOffset(2026, 1, 10, 3, 0, 0, TimeSpan.Zero)) };
        var ledger = new PanelWakeLedger(new FakeTimeProvider(Now));

        ledger.Restore(PanelWakeStore.Recent(saved, Now, Window).Select(e => KeyValuePair.Create(e.Key, e.At)));

        Assert.Equal([Bay], ledger.DueNow([Bay], new HashSet<string> { "bay-freezing" }));
    }

    [Fact]
    public void A_delivery_from_just_before_a_deploy_is_honored()
    {
        // The case this exists for: restarted seconds later, the same standing alarm is not said again.
        var saved = new[] { new DeliveredAlarm("bay-freezing", Now - TimeSpan.FromSeconds(20)) };
        var ledger = new PanelWakeLedger(new FakeTimeProvider(Now));

        ledger.Restore(PanelWakeStore.Recent(saved, Now, Window).Select(e => KeyValuePair.Create(e.Key, e.At)));

        Assert.Empty(ledger.DueNow([Bay], new HashSet<string> { "bay-freezing" }));
    }

    [Theory]
    [InlineData(11.9, true)]
    [InlineData(12.1, false)]
    [InlineData(-11.9, true)]   // a clock that jumped backwards
    [InlineData(-12.1, false)]  // ...cannot pin an entry as permanently recent
    public void Only_deliveries_inside_the_window_either_way_are_kept(double hoursAgo, bool kept)
    {
        var saved = new[] { new DeliveredAlarm("bay-freezing", Now - TimeSpan.FromHours(hoursAgo)) };

        Assert.Equal(kept, PanelWakeStore.Recent(saved, Now, Window).Count == 1);
    }

    [Fact]
    public void A_restored_alarm_that_ended_while_the_service_was_down_can_fire_again()
    {
        var ledger = new PanelWakeLedger(new FakeTimeProvider(Now));
        ledger.Restore([KeyValuePair.Create("bay-freezing", Now)]);
        var knowable = new HashSet<string> { "bay-freezing" };

        // The bay had warmed by the time the service came back, so the restored key clears...
        Assert.Empty(ledger.DueNow([], knowable));
        Assert.DoesNotContain("bay-freezing", ledger.Standing);

        // ...and a fresh freeze is a fresh alarm, rather than being silenced by the old record.
        Assert.Equal([Bay], ledger.DueNow([Bay], knowable));
    }

    [Fact]
    public void A_delivery_records_when_it_happened()
    {
        var time = new FakeTimeProvider(Now);
        var ledger = new PanelWakeLedger(time);

        ledger.DueNow([Bay], new HashSet<string> { "bay-freezing" });
        ledger.Delivered(Bay);

        Assert.Equal(Now, ledger.DeliveredAt["bay-freezing"]);
    }

    // ── The file ─────────────────────────────────────────────────────────────

    [Fact]
    public void What_was_saved_comes_back_with_its_time()
    {
        var store = Store();

        Assert.True(store.Save([new DeliveredAlarm("bay-freezing", Now)]));

        Assert.Equal([new DeliveredAlarm("bay-freezing", Now)], store.Load());
    }

    [Fact]
    public void A_file_that_was_never_written_loads_as_nothing()
    {
        Assert.Empty(Store().Load());
    }

    [Fact]
    public void A_corrupt_file_loads_as_nothing_rather_than_throwing()
    {
        var path = Path.Combine(_directory, "panel-wake.json");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(path, "{ this is not the array it expects");

        // Starting fresh re-announces at worst once; throwing here would stop the service waking anyone.
        Assert.Empty(Store(path).Load());
    }

    [Fact]
    public void A_failed_write_leaves_the_last_good_file_intact()
    {
        var path = Path.Combine(_directory, "panel-wake.json");
        var store = Store(path);
        Assert.True(store.Save([new DeliveredAlarm("bay-freezing", Now)]));

        // Block the temporary file the next write needs, so that write fails.
        Directory.CreateDirectory(path + ".tmp");
        Assert.False(store.Save([new DeliveredAlarm("pump-failsafe", Now)]));

        Assert.Equal([new DeliveredAlarm("bay-freezing", Now)], store.Load());
    }

    [Fact]
    public void A_save_that_cannot_be_written_says_so_instead_of_throwing()
    {
        // A directory where the file should be: nothing can be written there.
        var path = Path.Combine(_directory, "taken");
        Directory.CreateDirectory(path);

        Assert.False(Store(path).Save([new DeliveredAlarm("bay-freezing", Now)]));
    }

    // ── Where the file lives ─────────────────────────────────────────────────

    [Fact]
    public void A_relative_path_is_refused_because_it_would_land_in_the_deploy_folder()
    {
        var path = Store("state/panel-wake.json").Path;

        Assert.True(Path.IsPathRooted(path));
        Assert.NotEqual("state/panel-wake.json", path);
    }

    [Fact]
    public void An_absolute_path_is_used_as_given()
    {
        var path = Path.Combine(_directory, "panel-wake.json");

        Assert.Equal(path, Store(path).Path);
    }

    [Fact]
    public void The_default_path_is_always_absolute()
    {
        Assert.True(Path.IsPathRooted(Store("").Path));
    }
}
