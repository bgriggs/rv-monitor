using RvMonitor.Server.Sources.Controllers;

namespace RvMonitor.Tests;

/// <summary>
/// The payloads below were captured from the live controllers on 2026-09-14, so these test the mapping
/// against what the devices actually send.
/// </summary>
public class ControllerProjectionTests
{
    private const string CirculateStatusJson =
        """
        {"asOf":"2026-09-14T03:25:36.3801588Z","startedAt":"2026-09-14T02:29:33.8926888Z","currentTemperatureF":66.578,
         "temperatureReadAt":"2026-09-14T03:25:36.3799778Z","activeStage":null,"solenoidIsOpen":false,
         "lastCirculationAt":null,"lastCirculationDurationSecs":null,"lastError":null,"lastErrorAt":null}
        """;

    private const string CirculateConfigJson =
        """
        {"Stage1":{"TempThresholdF":36,"CirculateFrequencyMins":20,"CirculateDurationSecs":10},
         "Stage2":{"TempThresholdF":18,"CirculateFrequencyMins":10,"CirculateDurationSecs":15},
         "CerboIP":"192.168.10.100","SensorVRMInstance":34,"TempCheckFrequencySecs":60}
        """;

    private const string TankStatusJson =
        """
        {"asOf":"2026-09-14T03:25:51.806889Z","currentTemperatureF":75.542,"relayIsOn":false,
         "relayChangedAt":"2026-09-14T03:02:51.4992567Z","monthlyOnHours":0,"monthlyOnPercent":0}
        """;

    private const string FuelPumpStatusJson =
        """{"fuelLevel":91.5,"voltage":0.254,"pumpOn":false,"state":"IDLE","manual":false,"failsafe":false}""";

    [Fact]
    public void Circulate_maps_status_and_settings()
    {
        var status = ControllerJson.Parse<CirculateStatusDto>(CirculateStatusJson);
        var config = ControllerJson.Parse<CirculateConfigDto>(CirculateConfigJson);

        var state = ControllerProjection.Circulate(status, config, SnapshotFixture.Values);

        Assert.NotNull(state);
        Assert.Equal(66.578, state.TempF!.Value, 3);
        Assert.Null(state.ActiveStage);
        Assert.False(state.ValveOpen);
        Assert.Equal(2, state.Stages.Count);
        Assert.Equal(36, state.Stages[0].ThresholdF);
        Assert.Equal(20, state.Stages[0].EveryMins);
        Assert.Equal(15, state.Stages[1].DurationSecs);
    }

    [Fact]
    public void Circulate_names_the_cerbo_sensor_it_follows()
    {
        var config = ControllerJson.Parse<CirculateConfigDto>(CirculateConfigJson);

        var state = ControllerProjection.Circulate(null, config, SnapshotFixture.Values);

        // Instance 34 is the Ruuvi named "Outside". Showing the name is what would reveal a controller
        // pointed at the wrong tag.
        Assert.Equal("Outside", state!.SensorName);
    }

    [Fact]
    public void Circulate_has_no_next_circulation_while_no_stage_is_active()
    {
        var status = ControllerJson.Parse<CirculateStatusDto>(CirculateStatusJson);
        var config = ControllerJson.Parse<CirculateConfigDto>(CirculateConfigJson);

        var state = ControllerProjection.Circulate(status, config, SnapshotFixture.Values);

        Assert.Null(state!.NextCirculationAt);
    }

    [Fact]
    public void Circulate_estimates_the_next_circulation_from_the_last_one()
    {
        var status = ControllerJson.Parse<CirculateStatusDto>(CirculateStatusJson)! with
        {
            ActiveStage = 1,
            LastCirculationAt = new DateTimeOffset(2026, 9, 14, 3, 0, 0, TimeSpan.Zero),
        };
        var config = ControllerJson.Parse<CirculateConfigDto>(CirculateConfigJson);

        var state = ControllerProjection.Circulate(status, config, SnapshotFixture.Values);

        // Stage 1 circulates every 20 minutes; the controller publishes no next time of its own.
        Assert.Equal(new DateTimeOffset(2026, 9, 14, 3, 20, 0, TimeSpan.Zero), state!.NextCirculationAt);
    }

    [Fact]
    public void Circulate_falls_back_to_process_start_when_it_has_not_run_yet()
    {
        var status = ControllerJson.Parse<CirculateStatusDto>(CirculateStatusJson)! with { ActiveStage = 2 };
        var config = ControllerJson.Parse<CirculateConfigDto>(CirculateConfigJson);

        var state = ControllerProjection.Circulate(status, config, SnapshotFixture.Values);

        // Its timer starts at process start, so that is the honest estimate. Stage 2 is every 10 min.
        Assert.Equal(status.StartedAt!.Value.AddMinutes(10), state!.NextCirculationAt);
    }

    [Fact]
    public void Tank_heat_maps_status_thresholds_and_events()
    {
        var status = ControllerJson.Parse<TankHeatStatusDto>(TankStatusJson);
        var config = new TankHeatConfigDto(34, 34.5);
        var events = new[]
        {
            new TankHeatEventDto(new DateTimeOffset(2026, 9, 14, 3, 2, 51, TimeSpan.Zero), false, 35.1),
        };

        var state = ControllerProjection.TankHeat(status, config, events, SnapshotFixture.Values, 33);

        Assert.NotNull(state);
        Assert.Equal(75.542, state.TempF!.Value, 3);
        Assert.False(state.RelayOn);
        Assert.Equal(34, state.OnBelowF);
        Assert.Equal(34.5, state.OffAboveF);
        Assert.Single(state.RecentEvents);
    }

    [Fact]
    public void Circulate_drops_an_error_that_a_later_reading_has_overtaken()
    {
        var status = ControllerJson.Parse<CirculateStatusDto>(CirculateStatusJson)! with
        {
            LastError = "No route to host 192.168.10.100:502",
            LastErrorAt = new DateTimeOffset(2026, 9, 14, 1, 0, 0, TimeSpan.Zero),
        };

        var state = ControllerProjection.Circulate(status, null, SnapshotFixture.Values);

        // The controller never clears lastError. It has read the temperature fine since, so showing a red
        // error would be wrong.
        Assert.Null(state!.LastError);
    }

    [Fact]
    public void Circulate_keeps_an_error_that_is_still_the_last_thing_that_happened()
    {
        var status = ControllerJson.Parse<CirculateStatusDto>(CirculateStatusJson)! with
        {
            LastError = "Temperature unavailable",
            LastErrorAt = new DateTimeOffset(2026, 9, 14, 3, 26, 0, TimeSpan.Zero),
        };

        var state = ControllerProjection.Circulate(status, null, SnapshotFixture.Values);

        Assert.Equal("Temperature unavailable", state!.LastError);
    }

    [Fact]
    public void Tank_heat_names_the_sensor_it_is_really_following_not_the_one_we_assumed()
    {
        // 75.51 °F is instance 31, "InvCompart". The configured hint says 33 ("Tanks"), which is the
        // mistake this is meant to expose: the name follows the temperature actually being reported.
        var status = ControllerJson.Parse<TankHeatStatusDto>(TankStatusJson);

        var state = ControllerProjection.TankHeat(status, null, [], SnapshotFixture.Values, 33);

        Assert.Equal("InvCompart", state!.SensorName);
    }

    [Fact]
    public void Tank_heat_keeps_quiet_when_two_sensors_share_the_temperature()
    {
        // Nothing in the capture reads 100 °F, so no sensor matches and no name may be claimed.
        var status = ControllerJson.Parse<TankHeatStatusDto>(TankStatusJson)! with { CurrentTemperatureF = 100 };

        var state = ControllerProjection.TankHeat(status, null, [], SnapshotFixture.Values, 33);

        Assert.Null(state!.SensorName);
    }

    [Fact]
    public void Fuel_pump_uses_plain_language_states()
    {
        var idle = ControllerJson.Parse<FuelPumpStatusDto>(FuelPumpStatusJson)!;

        var state = ControllerProjection.FuelPump(new FuelPumpReading(idle, 91.4, null, null), 150);

        Assert.Equal("Idle", state!.State);
        Assert.Equal(91.4, state.LevelPct!.Value, 1);
        // The raw sender is noisy, so the design shows the smoothed figure while keeping the raw one.
        Assert.Equal(91.5, state.RawLevelPct!.Value, 1);
        Assert.Equal(150, state.ManualRunLimitSecs);
    }

    [Theory]
    [InlineData("IDLE", "Idle")]
    [InlineData("PUMPING", "Pumping")]
    [InlineData("SHORT_WAIT", "Waiting to retry (1 h)")]
    [InlineData("LONG_WAIT", "Waiting to retry (6 h)")]
    [InlineData("MANUAL", "Manual")]
    public void Fuel_pump_translates_every_firmware_state(string firmware, string expected)
    {
        var status = new FuelPumpStatusDto(62, 0.5, true, firmware, false, false);

        var state = ControllerProjection.FuelPump(new FuelPumpReading(status, 62, null, 40), 150);

        Assert.Equal(expected, state!.State);
    }

    [Fact]
    public void Fuel_pump_failsafe_wins_over_the_reported_state()
    {
        var status = new FuelPumpStatusDto(12.4, 0.9, false, "FAILSAFE", false, true);

        var state = ControllerProjection.FuelPump(new FuelPumpReading(status, 12.4, null, null), 150);

        Assert.True(state!.Failsafe);
        Assert.Equal("Fail-safe tripped", state.State);
    }

    [Fact]
    public void Fuel_pump_counts_the_run_only_while_it_is_manual()
    {
        var manual = new FuelPumpStatusDto(62, 0.5, true, "MANUAL", true, false);
        var auto = new FuelPumpStatusDto(62, 0.5, true, "PUMPING", false, false);

        // An automatic fill stops itself at 90 % or 3 minutes; only a manual run needs the dashboard's limit.
        Assert.Equal(40, ControllerProjection.FuelPump(new FuelPumpReading(manual, 62, null, 40), 150)!.ManualRunSecs);
        Assert.Null(ControllerProjection.FuelPump(new FuelPumpReading(auto, 62, null, 40), 150)!.ManualRunSecs);
    }

    [Fact]
    public void Sources_that_have_said_nothing_project_to_null()
    {
        Assert.Null(ControllerProjection.Circulate(null, null, SnapshotFixture.Values));
        Assert.Null(ControllerProjection.TankHeat(null, null, [], SnapshotFixture.Values, 33));
        Assert.Null(ControllerProjection.FuelPump(null, 150));
    }
}
