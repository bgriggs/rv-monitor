using RvMonitor.Server.Model;
using RvMonitor.Server.Options;
using RvMonitor.Server.Panel;
using RvMonitor.Server.Sources;
using RvMonitor.Server.Sources.Victron;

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
            Sources = Sources(offline: SourceKeys.Victron),
        };

        // The sensor said 12 °F an hour ago and has not spoken since. Waking someone over that number is
        // worse than staying quiet, because they will act on a reading that is no longer true.
        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
    }

    [Theory]
    [InlineData("outside")]
    [InlineData("tanks")]
    [InlineData(null)]
    public void A_freezing_bay_wakes_the_panel_whichever_sensor_the_controller_acts_on(string? tankSource)
    {
        // "outside" is the normal case. The alarm once believed only "tanks", so swapping the controller's
        // sensors switched it off without anyone noticing.
        var alarm = Assert.Single(
            PanelAlarms.Standing(State(tankBayF: 30, tankSource: tankSource), Options, Nothing));

        Assert.Equal("bay-freezing", alarm.Key);
        Assert.Contains("30", alarm.Spoken);
    }

    [Fact]
    public void A_freezing_bay_wakes_the_panel_with_the_tank_controller_down()
    {
        var state = State(tankBayF: 30) with
        {
            Sources = Sources(offline: SourceKeys.TankHeat),
            TankHeat = null,
        };

        Assert.Equal("bay-freezing", Assert.Single(PanelAlarms.Standing(state, Options, Nothing)).Key);
    }

    [Fact]
    public void A_cold_night_outside_does_not_wake_the_panel_while_the_bay_is_warm()
    {
        // The controller acts on the Outside sensor, which is under freezing most winter nights. Waking
        // someone for the weather would get the panel unplugged.
        var state = State(tankBayF: 45, tankSource: "outside", outsideF: 18);

        Assert.Contains("bay-freezing", PanelAlarms.Knowable(state, Options));
        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
    }

    [Fact]
    public void A_bay_sensor_that_is_not_reporting_leaves_the_bay_unknown()
    {
        var disconnected = State(tankBayF: 30, bayReporting: false);
        var missing = State() with { Temperatures = [Sensor(34, "Outside", 18)] };

        foreach (var state in new[] { disconnected, missing })
        {
            Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(state, Options));
            Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
        }
    }

    [Fact]
    public void A_bay_reading_is_believed_while_steady_but_not_once_it_is_old()
    {
        // The Cerbo sends only changes, so a few quiet minutes mean a steady bay rather than a dead sensor.
        var steady = State(tankBayF: 30, bayReadAt: DateTimeOffset.UnixEpoch.AddMinutes(-20));
        var old = State(tankBayF: 30, bayReadAt: DateTimeOffset.UnixEpoch.AddMinutes(-31));

        Assert.Single(PanelAlarms.Standing(steady, Options, Nothing));
        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(old, Options));
        Assert.Empty(PanelAlarms.Standing(old, Options, Nothing));
    }

    [Fact]
    public void A_freezing_reading_published_by_the_cerbo_reaches_the_alarm()
    {
        // Through the real cache and projection, so a change to how sensors are identified there cannot
        // disconnect the alarm while every hand-built state above still passes.
        var cache = new VictronCache(TimeProvider.System);
        cache.Accept("N/portal/temperature/33/CustomName", """{"value":"Tanks"}""");
        cache.Accept("N/portal/temperature/33/Connected", """{"value":1}""");
        cache.Accept("N/portal/temperature/33/Temperature", """{"value":-1}""");
        var state = State() with
        {
            AsOf = TimeProvider.System.GetUtcNow(),
            Temperatures = VictronProjection.Temperatures(cache.Values),
        };

        Assert.Equal("bay-freezing", Assert.Single(PanelAlarms.Standing(state, Options, Nothing)).Key);
    }

    [Fact]
    public void The_bay_sensor_can_be_renumbered_after_a_re_pair()
    {
        var state = State() with { Temperatures = [Sensor(41, "Tanks", 30)] };

        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
        Assert.Single(PanelAlarms.Standing(state, new PanelOptions { BaySensorInstance = 41 }, Nothing));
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
        Assert.DoesNotContain("starter-battery", PanelAlarms.Knowable(State(starterAlarm: true), Options));
    }

    [Fact]
    public void A_disconnected_sensor_is_not_a_frozen_tank()
    {
        // A one-wire sensor that has lost its bus reports a sentinel like -127 °F. Waking the coach to
        // announce "the tank bay is at -127 degrees" trains everyone to ignore the panel.
        Assert.Empty(PanelAlarms.Standing(State(tankBayF: -127), Options, Nothing));
        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(State(tankBayF: -127), Options));
    }

    [Fact]
    public void A_condition_whose_source_is_offline_is_unknown_rather_than_clear()
    {
        var state = State(tankBayF: 12) with { Sources = Sources(offline: SourceKeys.Victron) };

        // Not in Knowable is what stops the caller reading the empty result as "the bay warmed up".
        Assert.Empty(PanelAlarms.Standing(state, Options, Nothing));
        Assert.DoesNotContain("bay-freezing", PanelAlarms.Knowable(state, Options));
        Assert.Contains("pump-failsafe", PanelAlarms.Knowable(state, Options));
    }

    [Fact]
    public void A_cabin_with_no_reading_cannot_be_judged()
    {
        var state = State(cabinF: null);

        Assert.DoesNotContain("cabin-cold", PanelAlarms.Knowable(state, Options));
        // The heater source is still online, so everything else about it is judged as usual.
        Assert.Contains("heater-lockout", PanelAlarms.Knowable(state, Options));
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
        string? tankSource = "outside",
        double? outsideF = 50,
        bool bayReporting = true,
        DateTimeOffset? bayReadAt = null,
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
            Temperatures:
            [
                Sensor(34, "Outside", outsideF),
                Sensor(33, "Tanks", tankBayF) with { Reporting = bayReporting, LastReadingAt = bayReadAt ?? DateTimeOffset.UnixEpoch },
            ],
            Circulate: new CirculateState(waterLineF, null, null, null, false, null, null, null, null, null, null, []),
            TankHeat: new TankHeatState(
                tankSource switch { "outside" => outsideF, "tanks" => tankBayF, _ => null }, tankSource, null, null, false, null, null, null, 38, 45, null, []),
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

    private static TemperatureSensor Sensor(int instance, string name, double? tempF) =>
        new($"temperature/{instance}", name, tempF, null, null, 2.8, LowBattery: false, Reporting: true,
            LastReadingAt: DateTimeOffset.UnixEpoch);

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
