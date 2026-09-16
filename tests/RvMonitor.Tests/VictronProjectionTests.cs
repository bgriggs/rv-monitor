using RvMonitor.Server.Sources.Victron;

namespace RvMonitor.Tests;

/// <summary>
/// Every expected value here was read off the live Cerbo on 2026-09-13, so these assert the mapping
/// against the real system rather than against our own assumptions about it.
/// </summary>
public class VictronProjectionTests
{
    [Fact]
    public void Battery_reads_the_shunt()
    {
        var battery = VictronProjection.Battery(SnapshotFixture.Values);

        Assert.NotNull(battery);
        Assert.Equal(99.7, battery.Soc!.Value, 1);
        Assert.Equal(13.45, battery.Voltage!.Value, 2);
        Assert.Equal(0.4, battery.Current!.Value, 1);
        Assert.Equal(600, battery.CapacityAh);
        Assert.Equal("Idle", battery.State);
        // The shunt reports no time-to-go while the battery is not discharging.
        Assert.Null(battery.TimeToGoSecs);
    }

    [Fact]
    public void Battery_surfaces_the_standing_starter_alarm()
    {
        var battery = VictronProjection.Battery(SnapshotFixture.Values);

        // The shunt's aux input reads -0.01 V, so LowStarterVoltage sits at 2. It is a real standing
        // alarm and the design gives it a permanent pill.
        Assert.True(battery!.StarterAlarm);
        Assert.Equal(-0.01, battery.StarterVoltage!.Value, 2);
    }

    [Fact]
    public void Dc_system_reads_the_house_loads()
    {
        var dc = VictronProjection.DcSystem(SnapshotFixture.Values);

        Assert.NotNull(dc);
        Assert.Equal(71, dc.Power!.Value, 0);
        Assert.Equal(5.3, dc.Current!.Value, 1);
    }

    [Fact]
    public void Pv_lists_both_banks_by_their_custom_names()
    {
        var pv = VictronProjection.Pv(SnapshotFixture.Values);

        Assert.NotNull(pv);
        Assert.Equal(2, pv.Chargers.Count);
        Assert.Contains(pv.Chargers, c => c.Name == "Solar Bank 1");
        Assert.Contains(pv.Chargers, c => c.Name == "Solar Bank 2");
        // Captured at night: everything is off, which must read as 0 W and stage Off, not as missing.
        Assert.All(pv.Chargers, c => Assert.Equal("Off", c.Stage));
        Assert.Equal(0, pv.Power!.Value, 0);
    }

    [Fact]
    public void Inverter_maps_mode_state_and_split_phase()
    {
        var inverter = VictronProjection.Inverter(SnapshotFixture.Values);

        Assert.NotNull(inverter);
        Assert.Equal("MultiPlus-II 12/3000/120-50 2x120V", inverter.Product);
        Assert.Equal("On", inverter.Mode);
        Assert.Equal("Float", inverter.State);
        // L2 is passthru only: the design warns that those loads die with shore power.
        Assert.True(inverter.L2PassthruOnly);
        Assert.All(inverter.Alarms, a => Assert.Equal("ok", a.Level));
    }

    [Fact]
    public void Ac_loads_split_across_both_legs()
    {
        var loads = VictronProjection.AcLoads(SnapshotFixture.Values);

        Assert.NotNull(loads);
        Assert.Equal(273, loads.L1!.Power!.Value, 0);
        Assert.Equal(347, loads.L2!.Power!.Value, 0);
        Assert.Equal(620, loads.Power!.Value, 0);
        Assert.Equal(60.09, loads.Frequency!.Value, 2);
    }

    [Fact]
    public void Ac_input_reports_shore_while_the_generator_is_stopped()
    {
        var values = SnapshotFixture.Values;
        var input = VictronProjection.AcInput(values, VictronProjection.Generator(values));

        Assert.NotNull(input);
        Assert.True(input.Connected);
        Assert.Equal("Shore power", input.Source);
        Assert.Equal(705, input.Power!.Value, 0);
        Assert.Equal(20, input.CurrentLimitA!.Value, 0);
    }

    [Fact]
    public void Ac_input_reads_as_generator_while_the_generator_runs()
    {
        var values = SnapshotFixture.Values;
        var running = VictronProjection.Generator(values)! with { State = "Running" };

        // Shore and the generator share one input through a transfer switch, so the Cerbo cannot tell
        // them apart: the generator's state is what decides.
        var input = VictronProjection.AcInput(values, running);

        Assert.Equal("Generator", input!.Source);
    }

    [Fact]
    public void Generator_is_stopped_with_auto_start_armed()
    {
        var generator = VictronProjection.Generator(SnapshotFixture.Values);

        Assert.NotNull(generator);
        Assert.Equal("Stopped", generator.State);
        Assert.True(generator.CanStart);
        Assert.False(generator.CanStop);
        Assert.False(generator.StartedByAutoStart);
        Assert.True(generator.AutoStartEnabled);
        Assert.Equal(25, generator.AutoStartSoc!.Value, 0);
        Assert.Equal(75, generator.AutoStopSoc!.Value, 0);
        Assert.Equal(676, generator.TotalRuntimeHours!.Value, 0);
        Assert.Equal(0, generator.ErrorCode);
    }

    [Fact]
    public void Generator_last_start_comes_back_as_a_real_time()
    {
        var generator = VictronProjection.Generator(SnapshotFixture.Values);

        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1789197111),
            generator!.LastStartAt);
    }

    [Fact]
    public void Temperatures_convert_to_fahrenheit_and_keep_their_names()
    {
        var sensors = VictronProjection.Temperatures(SnapshotFixture.Values);

        var cabin = sensors.Single(s => s.Name == "Cabin");
        // 23.465 °C
        Assert.Equal(74.2, cabin.TempF!.Value, 1);
        Assert.Equal(35.7, cabin.Humidity!.Value, 1);
        Assert.True(cabin.Reporting);

        var outside = sensors.Single(s => s.Name == "Outside");
        Assert.Equal(66.7, outside.TempF!.Value, 1);
        Assert.Null(outside.PressureHpa);
    }

    [Fact]
    public void Temperatures_flag_the_low_sensor_battery()
    {
        var sensors = VictronProjection.Temperatures(SnapshotFixture.Values);

        var heaterBay = sensors.Single(s => s.Name == "Diesel Heater Compartment");
        Assert.True(heaterBay.LowBattery);
        Assert.Equal(2.479, heaterBay.SensorBatteryV!.Value, 3);
    }

    [Fact]
    public void Temperatures_include_the_paired_tag_that_is_not_reporting()
    {
        var sensors = VictronProjection.Temperatures(SnapshotFixture.Values);

        // Ruuvi 0164 is paired but has no temperature service, so it only exists in the BLE device list.
        // The design still shows it, as "Not reporting" rather than as missing.
        var silent = sensors.Single(s => s.Name == "Ruuvi 0164");
        Assert.False(silent.Reporting);
        Assert.Null(silent.TempF);

        Assert.Equal(7, sensors.Count(s => s.Reporting));
        Assert.Equal(8, sensors.Count);
    }
}
