using RvMonitor.Server.Model;
using RvMonitor.Server.Options;
using RvMonitor.Server.Panel;
using RvMonitor.Server.Sources;
using RvMonitor.Server.Sources.Controllers;

namespace RvMonitor.Tests;

/// <summary>
/// These rules turn a screen on in a dark RV in the middle of the night, so what they must get right is
/// not firing: never on a stale reading, never twice for one condition, and never on a sensor resting on
/// the threshold. The cost of a missed alarm is a frozen tank; the cost of a false one is the panel being
/// switched off before the night that matters.
/// </summary>
public class PanelAlarmTests
{
    private static readonly PanelOptions Options = new();
    private static readonly HashSet<string> Nothing = [];

    [Fact]
    public void A_freezing_tank_bay_wakes_the_panel()
    {
        var alarms = PanelAlarms.Standing(State(tankBayF: 30), Options, Nothing);

        var alarm = Assert.Single(alarms);
        Assert.Equal("bay-freezing", alarm.Key);
        Assert.Equal("freeze", alarm.Area);
        Assert.Contains("30", alarm.Spoken);
    }

    [Fact]
    public void A_tank_bay_above_freezing_does_not()
    {
        Assert.Empty(PanelAlarms.Standing(State(tankBayF: 36), Options, Nothing));
    }

    [Fact]
    public void A_freezing_reading_from_an_offline_source_is_not_believed()
    {
        var state = State(tankBayF: 12) with
        {
            Sources = Sources(offline: SourceKeys.TankHeat),
        };

        // The sensor said 12 °F an hour ago and has not spoken since. Waking someone over that number is
        // worse than staying quiet, because they will act on a reading that is no longer true.
        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
    }

    [Fact]
    public void Only_a_reading_from_the_tanks_sensor_can_judge_the_bay()
    {
        Assert.Contains("bay-freezing", PanelAlarms.Knowable(State(tankBayF: 30, tankSource: "tanks")));
        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(State(tankBayF: 30, tankSource: "outside")));
        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(State(tankBayF: 30, tankSource: null)));
    }

    [Fact]
    public void A_cold_night_read_from_the_outside_fallback_does_not_wake_the_panel()
    {
        // The Tanks sensor has stopped and the controller is acting on the Outside sensor, which is under
        // freezing most winter nights. The bay itself is unknown, and the controller is already heating on
        // the colder reading; waking someone for the weather would get the panel unplugged.
        var state = State(tankBayF: 18, tankSource: "outside");

        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
    }

    [Fact]
    public void No_tank_reading_at_all_does_not_wake_the_panel()
    {
        // Neither sensor is reading, so the controller holds the heaters on by itself. That is the alert
        // strip's business, not a reason to turn a screen on at 2 am.
        Assert.Empty(PanelAlarms.Standing(State(tankBayF: 30, tankSource: null), Options, Nothing));
    }

    [Fact]
    public void A_freezing_reading_that_has_stopped_moving_does_not_wake_the_panel()
    {
        // A fresh status carrying a Tanks reading from half an hour before: the projection turns that into no
        // reading, and the bay is then unknown here exactly as it is with no reading at all.
        var stuck = ControllerJson.Parse<TankHeatStatusDto>(
            """
            {"asOf":"2026-09-21T03:10:05Z","currentTemperatureF":28.4,"relayIsOn":false,
             "relayChangedAt":"2026-09-21T01:00:00Z","monthlyOnHours":4,"monthlyOnPercent":1,"override":null,
             "temperatureSource":"tanks","temperatureReadAt":"2026-09-21T02:40:00Z"}
            """);
        var state = State() with
        {
            TankHeat = ControllerProjection.TankHeat(stuck, null, [], SnapshotFixture.Values, 33),
        };

        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(state));
        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
    }

    [Fact]
    public void A_standing_alarm_holds_until_the_reading_clears_the_margin()
    {
        var standing = new HashSet<string> { "bay-freezing" };

        // Default margin is 2 °F, so 33.5 is still standing and 34.5 has finally cleared.
        Assert.Single(PanelAlarms.Standing(State(tankBayF: 33.5), Options, standing));
        Assert.Empty(PanelAlarms.Standing(State(tankBayF: 34.5), Options, standing));
    }

    [Fact]
    public void A_latched_fuel_pump_failsafe_wakes_the_panel_at_the_aux_tank_card()
    {
        var alarms = PanelAlarms.Standing(State(failsafe: true), Options, Nothing);

        var alarm = Assert.Single(alarms);
        Assert.Equal("pump-failsafe", alarm.Key);
        Assert.Equal("fuel", alarm.Area);
    }

    [Fact]
    public void A_heater_fault_lockout_wakes_the_panel_at_the_heater_card()
    {
        var alarms = PanelAlarms.Standing(State(activity: "Fault Lockout"), Options, Nothing);

        var alarm = Assert.Single(alarms);
        Assert.Equal("heater-lockout", alarm.Key);
        Assert.Equal("heater", alarm.Area);
    }

    [Fact]
    public void A_cabin_under_its_minimum_only_counts_once_it_is_past_the_margin()
    {
        // Minimum 45 °F, margin 5, so the alarm starts at 40: 43 is still the band the manager works in.
        Assert.Empty(PanelAlarms.Standing(State(cabinF: 43, minimumF: 45), Options, Nothing));

        var alarm = Assert.Single(PanelAlarms.Standing(State(cabinF: 39, minimumF: 45), Options, Nothing));
        Assert.Equal("cabin-cold", alarm.Key);
        Assert.Equal("heater", alarm.Area);
    }

    [Fact]
    public void A_starter_battery_alarm_does_not_wake_the_panel()
    {
        // It is a morning problem — nobody drives at 2 am — and on this RV the sense wire reads about 0 V,
        // so it stands permanently and spoke itself aloud on every restart. It stays on the alert strip.
        Assert.Empty(PanelAlarms.Standing(State(starterAlarm: true), Options, Nothing));
        Assert.DoesNotContain("starter-battery", PanelAlarms.Knowable(State(starterAlarm: true)));
    }

    [Fact]
    public void A_disconnected_sensor_is_not_a_frozen_tank()
    {
        // A one-wire sensor that has lost its bus reports a sentinel like -127 °F. Waking the coach to
        // announce "the tank bay is at -127 degrees" trains everyone to ignore the panel.
        Assert.Empty(PanelAlarms.Standing(State(tankBayF: -127), Options, Nothing));
        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(State(tankBayF: -127)));
    }

    [Fact]
    public void A_condition_whose_source_is_offline_is_unknown_rather_than_clear()
    {
        var state = State(tankBayF: 12) with { Sources = Sources(offline: SourceKeys.TankHeat) };

        // Not in Knowable is what stops the caller reading the empty result as "the bay warmed up".
        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(state));
        Assert.Contains("pump-failsafe", PanelAlarms.Knowable(state));
    }

    [Fact]
    public void A_cabin_with_no_reading_cannot_be_judged()
    {
        var state = State(cabinF: null);

        Assert.DoesNotContain("cabin-cold", PanelAlarms.Knowable(state));
        // The heater source is still online, so everything else about it is judged as usual.
        Assert.Contains("heater-lockout", PanelAlarms.Knowable(state));
    }

    [Fact]
    public void A_quiet_rig_wakes_nobody()
    {
        Assert.Empty(PanelAlarms.Standing(State(), Options, Nothing));
    }

    [Fact]
    public void Several_conditions_at_once_all_come_back()
    {
        var alarms = PanelAlarms.Standing(State(tankBayF: 28, failsafe: true, activity: "Fault Lockout"), Options, Nothing);

        Assert.Equal(3, alarms.Count);
    }

    private static RvState State(
        double? tankBayF = 55,
        string? tankSource = "tanks",
        double? waterLineF = 55,
        double? cabinF = 68,
        double minimumF = 45,
        bool failsafe = false,
        bool starterAlarm = false,
        string activity = "Minimum Temperature",
        string generatorState = "Stopped") =>
        new(
            AsOf: DateTimeOffset.UnixEpoch,
            Sources: Sources(),
            Battery: new BatteryState(80, 52.1, -3, -150, null, null, null, "Discharging", 12.6, starterAlarm, []),
            DcSystem: null,
            Pv: null,
            Inverter: null,
            AcLoads: null,
            AcInput: null,
            Generator: new GeneratorState(
                generatorState, null, false, null, null, null, null, null, false, false, null, null, false, null,
                CanStart: true, CanStop: false),
            Temperatures: [],
            Circulate: new CirculateState(waterLineF, null, null, null, false, null, null, null, null, null, null, []),
            TankHeat: new TankHeatState(
                tankSource is null ? null : tankBayF, tankSource, null, null, false, null, null, null, 38, 45, null, []),
            FuelPump: new FuelPumpState(60, 60, false, "Idle", false, failsafe, null, null, 150),
            DieselHeater: new DieselHeaterState(
                AsOf: null,
                Enabled: true,
                Away: false,
                Activity: activity,
                ActivitySince: null,
                Rationing: false,
                Cabin: new CabinReading(cabinF, "Cabin"),
                OutsideTemperatureF: null,
                IntakeTemperatureF: null,
                PanelTemperatureF: null,
                Heater: null,
                WarmUpPlan: null,
                Hold: null,
                ManualOverride: null,
                UserControl: null,
                Faults: null,
                Fuel: null,
                BatterySoc: null,
                HeatModel: null,
                ClockSynchronized: true,
                LastError: null,
                LastErrorAt: null,
                Settings: new DieselHeaterSettings(true, minimumF, 2, 3, new WakeTargetSettings("07:30", 68), 120, 30),
                RecentEvents: []));

    private static Dictionary<string, SourceHealth> Sources(string? offline = null) =>
        SourceKeys.All.ToDictionary(
            source => source.Key,
            source => new SourceHealth(
                source.Key,
                source.Name,
                source.Detail,
                source.Key == offline ? SourceHealth.Offline : SourceHealth.Online,
                DateTimeOffset.UnixEpoch));
}
