using System.Text.Json;
using RvMonitor.Server.Sources.Controllers;
using RvMonitor.Server.Sources.DieselHeater;

namespace RvMonitor.Tests;

/// <summary>
/// The status and settings below are the real payloads from the manager on rv-server, captured on the
/// evening of 2026-09-15 Mountain (02:50 UTC on the 16th) while it was holding the Minimum Temperature.
/// </summary>
public class HeaterProjectionTests
{
    private const string StatusJson =
        """
        {"asOf":"2026-09-16T02:50:02.2158962Z","enabled":true,"away":false,"activity":"minimum",
         "activitySince":"2026-09-16T01:39:00.6489612Z","rationing":false,
         "cabin":{"temperatureF":71.8,"source":"ruuvi"},"outsideTemperatureF":52.4,"intakeTemperatureF":57.6,
         "panelTemperatureF":68,
         "heater":{"reachable":true,"on":false,"runState":"stopped","heatLevel":1,"mode":"manual",
                   "faultCode":99,"lastFaultCode":32,"supplyVoltage":13.6},
         "warmUpPlan":{"wakeAt":"2026-09-16T13:30:00Z","targetF":67,"reachBy":"2026-09-16T12:10:00Z",
                       "startAt":"2026-09-16T11:10:00Z","heatLevelCap":4,
                       "levels":[{"from":"2026-09-16T11:10:45.7316488Z","heatLevel":4}],
                       "estimatedFuelGal":0.099,"extraLearningMargin":true,"reachable":true},
         "hold":null,"manualOverride":null,"faults":{"retriesUsed":0,"nextRetryAt":null},
         "fuel":{"senderLevelPct":78,"transferPumpState":"idle","transferPumpKnown":true,"fuelDepthCm":null,
                 "auxTankGal":null,"fuelConsumedGal":0,"fuelConsumedSince":"2026-09-16T01:39:00.355226Z",
                 "calibrationPoints":1,"fuelUseFactor":1},
         "batterySoc":99.8,
         "heatModel":{"warmUpsLearned":0,"fittedAt":"2026-09-16T02:44:37.4331216Z","minutesLearned":61,
                      "lossPerMinute":0.00364,"gainPerMinuteF":[0.08,0.14,0.2,0.26],"startDelayMins":5},
         "clockSynchronized":true,"lastError":null,"lastErrorAt":null}
        """;

    private const string ConfigJson =
        """
        {"enabled":true,"minimumTemperatureF":45,"hysteresisF":5,"faultRetries":3,
         "wakeTarget":{"time":"07:30","temperatureF":67},"holdLimitMins":240,"warmUpMarginMins":20}
        """;

    private static (HeaterStatusDto Status, HeaterConfigDto Config) Parse() =>
        (ControllerJson.Parse<HeaterStatusDto>(StatusJson)!, ControllerJson.Parse<HeaterConfigDto>(ConfigJson)!);

    [Fact]
    public void Activity_uses_the_designs_vocabulary()
    {
        var (status, config) = Parse();

        var state = HeaterProjection.Project(status, config, []);

        Assert.Equal("Minimum", state!.Activity);
        Assert.Equal(new DateTimeOffset(2026, 9, 16, 1, 39, 0, 648, TimeSpan.Zero).AddTicks(9612), state.ActivitySince);
        Assert.False(state.Away);
        Assert.False(state.Rationing);
        Assert.True(state.ClockSynchronized);
    }

    [Theory]
    [InlineData("warmUp", "Warm-up")]
    [InlineData("hold", "Hold")]
    [InlineData("manualOverride", "Manual Override")]
    [InlineData("userControl", "User Control")]
    [InlineData("faultLockout", "Fault Lockout")]
    [InlineData("disabled", "Disabled")]
    public void Every_activity_maps_to_its_designed_name(string raw, string expected)
    {
        var (status, config) = Parse();

        var state = HeaterProjection.Project(status with { Activity = raw }, config, []);

        Assert.Equal(expected, state!.Activity);
    }

    [Fact]
    public void Outside_user_control_there_is_none()
    {
        // The captured status predates User Control, so its absence must read the same as "userControl": null.
        var (status, config) = Parse();

        Assert.Null(HeaterProjection.Project(status, config, [])!.UserControl);
    }

    [Fact]
    public void User_control_carries_the_level_and_the_times_the_contract_describes()
    {
        var (_, config) = Parse();
        var status = ControllerJson.Parse<HeaterStatusDto>(
            """
            {"asOf":"2026-09-21T03:10:05Z","enabled":true,"away":false,"activity":"userControl",
             "activitySince":"2026-09-21T03:10:00Z","rationing":false,"clockSynchronized":true,
             "userControl":{"on":true,"heatLevel":3,"startedAt":"2026-09-21T03:10:00Z","endsAt":"2026-09-21T05:10:00Z"}}
            """)!;

        var state = HeaterProjection.Project(status, config, [])!;

        Assert.Equal("User Control", state.Activity);
        Assert.NotNull(state.UserControl);
        Assert.True(state.UserControl.On);
        Assert.Equal(3, state.UserControl.HeatLevel);
        Assert.Equal(new DateTimeOffset(2026, 9, 21, 3, 10, 0, TimeSpan.Zero), state.UserControl.StartedAt);
        Assert.Equal(new DateTimeOffset(2026, 9, 21, 5, 10, 0, TimeSpan.Zero), state.UserControl.EndsAt);
    }

    [Fact]
    public void A_heater_held_off_carries_no_heat_level()
    {
        var (status, config) = Parse();
        var held = status with
        {
            Activity = "userControl",
            UserControl = new HeaterUserControlDto(false, 2, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(2)),
        };

        var control = HeaterProjection.Project(held, config, [])!.UserControl;

        // A level beside "held off" would read as the heater running.
        Assert.NotNull(control);
        Assert.False(control.On);
        Assert.Null(control.HeatLevel);
    }

    [Fact]
    public void User_control_without_its_end_time_is_not_presented()
    {
        var (status, config) = Parse();
        var broken = status with
        {
            UserControl = new HeaterUserControlDto(true, 3, DateTimeOffset.UnixEpoch, null),
        };

        // Every User Control ends; one that does not say when is not one the UI can describe.
        Assert.Null(HeaterProjection.Project(broken, config, [])!.UserControl);
    }

    [Fact]
    public void User_control_that_does_not_say_on_or_off_is_not_presented()
    {
        var (_, config) = Parse();
        var status = ControllerJson.Parse<HeaterStatusDto>(
            """
            {"asOf":"2026-09-21T03:10:05Z","enabled":true,"activity":"userControl","clockSynchronized":true,
             "userControl":{"heatLevel":null,"startedAt":"2026-09-21T03:10:00Z","endsAt":"2026-09-21T05:10:00Z"}}
            """)!;

        // Read as false, a missing "on" would put "held off" on the wall for a heater nobody knows the state of.
        Assert.Null(HeaterProjection.Project(status, config, [])!.UserControl);
    }

    [Fact]
    public void Heater_readings_map_including_no_fault()
    {
        var (status, config) = Parse();

        var heater = HeaterProjection.Project(status, config, [])!.Heater;

        Assert.NotNull(heater);
        Assert.True(heater.Reachable);
        Assert.False(heater.On);
        Assert.Equal("Stopped", heater.RunState);
        Assert.Equal("Manual", heater.Mode);
        // 99 is the heater's "no fault" code and its normal idle value, so it must not reach the UI as a
        // fault at all.
        Assert.Null(heater.FaultCode);
        // The last code it did report is kept: the design shows it as history.
        Assert.Equal(32, heater.LastFaultCode);
        Assert.Equal(13.6, heater.SupplyVoltage!.Value, 1);
    }

    [Fact]
    public void The_warm_up_plan_carries_its_times_and_estimate()
    {
        var (status, config) = Parse();

        var plan = HeaterProjection.Project(status, config, [])!.WarmUpPlan;

        Assert.NotNull(plan);
        Assert.Equal(67, plan.TargetF);
        Assert.Equal(4, plan.HeatLevelCap);
        Assert.Equal(0.099, plan.EstimatedFuelGal!.Value, 3);
        Assert.True(plan.ExtraLearningMargin);
        Assert.True(plan.Reachable);
        Assert.Single(plan.Levels);
    }

    [Fact]
    public void A_real_fault_code_is_kept()
    {
        var (status, config) = Parse();
        var faulted = status with { Heater = status.Heater! with { FaultCode = 32 } };

        Assert.Equal(32, HeaterProjection.Project(faulted, config, [])!.Heater!.FaultCode);
    }

    [Theory]
    [InlineData("idle", "Idle")]
    [InlineData("pumping", "Pumping")]
    [InlineData("shortWait", "Waiting to retry (1 h)")]
    [InlineData("longWait", "Waiting to retry (6 h)")]
    [InlineData("manual", "Manual")]
    [InlineData("failsafe", "Fail-safe tripped")]
    public void Every_transfer_pump_state_reads_as_plain_language(string raw, string expected)
    {
        var (status, config) = Parse();
        var withPump = status with { Fuel = status.Fuel! with { TransferPumpState = raw } };

        // shortWait and longWait are exactly the states Rationing is about, so a raw camelCase code
        // reaching the screen would be at the worst possible moment.
        Assert.Equal(expected, HeaterProjection.Project(withPump, config, [])!.Fuel!.TransferPumpState);
    }

    [Fact]
    public void Settings_without_a_status_do_not_claim_the_clock_is_synchronized()
    {
        var (_, config) = Parse();

        // Null means "we cannot say", which is different from asserting the clock is fine.
        Assert.Null(HeaterProjection.Project(null, config, [])!.ClockSynchronized);
    }

    [Fact]
    public void Fuel_keeps_gallons_absent_until_calibration_covers_the_level()
    {
        var (status, config) = Parse();

        var fuel = HeaterProjection.Project(status, config, [])!.Fuel;

        Assert.NotNull(fuel);
        Assert.Equal(78, fuel.SenderLevelPct);
        Assert.Equal("Idle", fuel.TransferPumpState);
        // One calibration point: gallons and depth stay null, and the design shows "not yet", not zero.
        Assert.Null(fuel.AuxTankGal);
        Assert.Null(fuel.FuelDepthCm);
        Assert.Equal(1, fuel.CalibrationPoints);
    }

    [Fact]
    public void Settings_come_from_the_config_topic_because_status_carries_none()
    {
        var (status, config) = Parse();

        var settings = HeaterProjection.Project(status, config, [])!.Settings;

        Assert.NotNull(settings);
        Assert.Equal(45, settings.MinimumTemperatureF);
        Assert.Equal(5, settings.HysteresisF);
        Assert.Equal("07:30", settings.WakeTarget.Time);
        Assert.Equal(67, settings.WakeTarget.TemperatureF);
        Assert.Equal(240, settings.HoldLimitMins);
        Assert.Equal(20, settings.WarmUpMarginMins);
    }

    [Fact]
    public void A_status_with_no_settings_yet_still_projects()
    {
        var (status, _) = Parse();

        var state = HeaterProjection.Project(status, null, []);

        // Both topics are retained, but they arrive separately; the UI must survive the gap.
        Assert.NotNull(state);
        Assert.Null(state.Settings);
        Assert.Equal("Minimum", state.Activity);
    }

    [Fact]
    public void Nothing_from_the_manager_projects_to_null()
    {
        Assert.Null(HeaterProjection.Project(null, null, []));
    }

    [Theory]
    [InlineData("""{"type":"warmUpStarted","at":"2026-09-16T11:10:00Z"}""", "Warm-up started")]
    [InlineData("""{"type":"holdEnded","at":"2026-09-16T13:30:00Z","reason":"limit"}""", "Hold ended (Hold Limit reached)")]
    [InlineData("""{"type":"faultLockout","at":"2026-09-16T05:31:00Z"}""", "Fault Lockout — the heater stopped itself and will not restart")]
    [InlineData("""{"type":"heaterCommanded","at":"2026-09-16T04:58:00Z","on":true,"heatLevel":4}""", "Heater commanded on at Heat Level 4")]
    [InlineData("""{"type":"manualOverrideStarted","at":"2026-09-16T21:12:00Z","change":"switchedOn"}""", "Manual Override started · switched on by hand")]
    [InlineData("""{"type":"cabinSourceChanged","at":"2026-09-16T01:12:00Z","source":"panel"}""", "Cabin source changed to the Panel sensor")]
    [InlineData("""{"type":"enabledChanged","at":"2026-09-16T19:39:00Z","enabled":false}""", "Heater manager disabled — nothing is protecting the Cabin")]
    public void Events_become_plain_sentences(string json, string expected)
    {
        var raw = JsonDocument.Parse(json).RootElement;
        var dto = new HeaterEventDto(
            raw.GetProperty("at").GetDateTimeOffset(),
            raw.GetProperty("type").GetString()!,
            raw);

        Assert.Equal(expected, HeaterEventSentences.ToEvent(dto).Sentence);
    }

    [Theory]
    [InlineData("""{"type":"userControlStarted","at":"2026-09-21T03:10:00Z","on":true,"heatLevel":3,"endsAt":"2026-09-21T05:10:00Z"}""",
        "User Control started · on at Heat Level 3 for 2 h", "ok")]
    [InlineData("""{"type":"userControlStarted","at":"2026-09-21T03:10:00Z","on":false,"heatLevel":null,"endsAt":"2026-09-21T04:40:00Z"}""",
        "User Control started · heater held off for 1 h 30 m", "warn")]
    [InlineData("""{"type":"userControlStarted","at":"2026-09-21T03:10:00Z","on":false,"endsAt":"2026-09-21T03:55:00Z"}""",
        "User Control started · heater held off for 45 min", "warn")]
    [InlineData("""{"type":"userControlStarted","at":"2026-09-21T03:10:00Z","on":true,"heatLevel":2}""",
        "User Control started · on at Heat Level 2", "ok")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T04:00:00Z","reason":"user"}""",
        "User Control released", "ok")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T05:10:00Z","reason":"expired"}""",
        "User Control ended at its end time", "ok")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T04:20:00Z","reason":"minimumTemperature"}""",
        "User Control ended — the Cabin fell to the Minimum Temperature", "warn")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T04:20:00Z","reason":"rationing"}""",
        "User Control ended — Rationing started, so the manager took the heater back", "warn")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T04:20:00Z","reason":"cabinUnavailable"}""",
        "User Control ended — no sensor could read the Cabin; normal control resumes once it can be read", "warn")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T04:20:00Z","reason":"manualOverride"}""",
        "User Control ended — the heater was worked by hand", "warn")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T04:20:00Z","reason":"faultLockout"}""",
        "User Control ended by a Fault Lockout", "warn")]
    [InlineData("""{"type":"userControlEnded","at":"2026-09-21T04:20:00Z"}""",
        "User Control ended", "ink2")]
    public void User_control_events_read_as_sentences(string json, string expected, string tone)
    {
        var raw = JsonDocument.Parse(json).RootElement;
        var entry = HeaterEventSentences.ToEvent(new HeaterEventDto(
            raw.GetProperty("at").GetDateTimeOffset(),
            raw.GetProperty("type").GetString()!,
            raw));

        Assert.Equal(expected, entry.Sentence);
        Assert.Equal(tone, entry.Tone);
    }

    [Fact]
    public void An_event_carries_the_cabin_temperature_the_manager_stamped_on_it()
    {
        var raw = JsonDocument.Parse(
            """{"type":"warmUpStarted","at":"2026-09-16T11:10:00Z","cabinTemperatureF":61.2}""").RootElement;

        var entry = HeaterEventSentences.ToEvent(new HeaterEventDto(DateTimeOffset.UtcNow, "warmUpStarted", raw));

        Assert.Equal(61.2, entry.CabinTemperatureF);
        // Beside the sentence, not inside it: the list shows it in its own column
        Assert.Equal("Warm-up started", entry.Sentence);
    }

    [Fact]
    public void An_event_from_a_manager_that_could_not_read_the_cabin_carries_no_temperature()
    {
        var raw = JsonDocument.Parse("""{"type":"holdStarted","at":"2026-09-16T13:30:00Z"}""").RootElement;

        var entry = HeaterEventSentences.ToEvent(new HeaterEventDto(DateTimeOffset.UtcNow, "holdStarted", raw));

        // An em dash in the list rather than a temperature nothing measured
        Assert.Null(entry.CabinTemperatureF);
    }

    [Fact]
    public void An_event_with_an_unreadable_temperature_carries_none()
    {
        // Anything on the LAN can publish to this broker, and every event is read for a temperature now.
        // 1e400 parses as an infinity, which would travel as far as our own state and refuse to be written.
        var raw = JsonDocument.Parse(
            """{"type":"holdStarted","at":"2026-09-16T13:30:00Z","cabinTemperatureF":1e400}""").RootElement;

        var entry = HeaterEventSentences.ToEvent(new HeaterEventDto(DateTimeOffset.UtcNow, "holdStarted", raw));

        Assert.Null(entry.CabinTemperatureF);
        Assert.Equal("Hold started", entry.Sentence);
    }

    [Fact]
    public void An_unknown_event_still_reads_as_a_sentence()
    {
        var raw = JsonDocument.Parse("""{"type":"somethingNew","at":"2026-09-16T01:00:00Z"}""").RootElement;
        var dto = new HeaterEventDto(DateTimeOffset.UtcNow, "somethingNew", raw);

        // Better a plain type than a silent gap in the activity list.
        Assert.Equal("Something new", HeaterEventSentences.ToEvent(dto).Sentence);
    }

    [Fact]
    public void Reaching_the_target_late_reads_differently_from_on_time()
    {
        var onTime = JsonDocument.Parse("""{"type":"warmUpReached","at":"2026-09-16T12:04:00Z","onTime":true}""").RootElement;
        var late = JsonDocument.Parse("""{"type":"warmUpReached","at":"2026-09-16T12:40:00Z","onTime":false}""").RootElement;

        Assert.Equal(
            "Reached the Wake Target on time",
            HeaterEventSentences.ToEvent(new HeaterEventDto(DateTimeOffset.UtcNow, "warmUpReached", onTime)).Sentence);
        Assert.Equal(
            "Reached the Wake Target late",
            HeaterEventSentences.ToEvent(new HeaterEventDto(DateTimeOffset.UtcNow, "warmUpReached", late)).Sentence);
    }
}
