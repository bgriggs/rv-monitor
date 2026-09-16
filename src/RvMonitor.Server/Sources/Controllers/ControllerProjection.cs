using RvMonitor.Server.Model;
using RvMonitor.Server.Sources.Victron;

namespace RvMonitor.Server.Sources.Controllers;

/// <summary>
/// Maps the three controllers' payloads onto the dashboard's model, filling in the few things they do not
/// publish: the name of the Cerbo sensor each one follows, and when the next circulation is due.
/// </summary>
public static class ControllerProjection
{
    private static readonly IReadOnlyDictionary<string, string> PumpStates =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["IDLE"] = "Idle",
            ["PUMPING"] = "Pumping",
            ["SHORT_WAIT"] = "Waiting to retry (1 h)",
            ["LONG_WAIT"] = "Waiting to retry (6 h)",
            ["MANUAL"] = "Manual",
            ["FAILSAFE"] = "Fail-safe tripped",
        };

    public static CirculateState? Circulate(
        CirculateStatusDto? status,
        CirculateConfigDto? config,
        VictronValues victron)
    {
        if (status is null && config is null)
        {
            return null;
        }

        var stages = new List<CirculateStage>();
        if (config?.Stage1 is { } one)
        {
            stages.Add(new CirculateStage("Stage 1", one.TempThresholdF, one.CirculateFrequencyMins, one.CirculateDurationSecs));
        }

        if (config?.Stage2 is { } two)
        {
            stages.Add(new CirculateStage("Stage 2", two.TempThresholdF, two.CirculateFrequencyMins, two.CirculateDurationSecs));
        }

        // The controller never clears lastError, so an error from days ago would otherwise sit on the
        // screen forever. It is current only if nothing has been read successfully since.
        var errorIsCurrent = status?.LastError is not null
                             && (status.TemperatureReadAt is not { } read
                                 || status.LastErrorAt is not { } errored
                                 || errored >= read);

        return new CirculateState(
            status?.CurrentTemperatureF,
            status?.TemperatureReadAt,
            SensorName(victron, config?.SensorVRMInstance),
            status?.ActiveStage,
            status?.SolenoidIsOpen ?? false,
            status?.LastCirculationAt,
            status?.LastCirculationDurationSecs,
            NextCirculation(status, stages),
            errorIsCurrent ? status!.LastError : null,
            errorIsCurrent ? status!.LastErrorAt : null,
            status?.StartedAt,
            stages);
    }

    /// <summary>
    /// The controller publishes no next-circulation time and forgets its timer on restart, so this is an
    /// estimate from the last circulation — or from process start, which is where its own timer begins.
    /// </summary>
    private static DateTimeOffset? NextCirculation(CirculateStatusDto? status, IReadOnlyList<CirculateStage> stages)
    {
        if (status?.ActiveStage is not { } stageNumber)
        {
            return null;
        }

        var stage = stages.ElementAtOrDefault(stageNumber - 1);
        if (stage is null)
        {
            return null;
        }

        var from = status.LastCirculationAt ?? status.StartedAt;
        return from?.AddMinutes(stage.EveryMins);
    }

    public static TankHeatState? TankHeat(
        TankHeatStatusDto? status,
        TankHeatConfigDto? config,
        IReadOnlyList<TankHeatEventDto> events,
        VictronValues victron,
        int? sensorInstance)
    {
        if (status is null && config is null)
        {
            return null;
        }

        return new TankHeatState(
            status?.CurrentTemperatureF,
            TankSensorName(victron, sensorInstance, status?.CurrentTemperatureF),
            status?.RelayIsOn,
            status?.RelayChangedAt,
            status?.MonthlyOnHours,
            status?.MonthlyOnPercent,
            config?.TempThresholdDegF,
            config?.TempThresholdOffDegF,
            [.. events.Select(e => new TankHeatEvent(e.Timestamp, e.IsOn, e.TemperatureF))]);
    }

    public static FuelPumpState? FuelPump(FuelPumpReading? reading, int manualRunLimitSecs)
    {
        if (reading is null)
        {
            return null;
        }

        var status = reading.Status;
        var state = PumpStates.GetValueOrDefault(status.State, status.State);

        return new FuelPumpState(
            reading.SmoothedLevel,
            status.FuelLevel,
            status.PumpOn,
            status.Failsafe ? "Fail-safe tripped" : state,
            status.Manual,
            status.Failsafe,
            reading.StateSince,
            // Only a manual run is bounded by the dashboard; an automatic one stops itself at 90 % or 3 min.
            status.Manual && status.PumpOn ? reading.PumpOnSeconds : null,
            manualRunLimitSecs);
    }

    /// <summary>
    /// The tank controller does not publish which sensor it follows, so the configured instance is only a
    /// hint. The name is confirmed against the temperature it is actually reporting: if the hinted sensor
    /// does not match, the Cerbo sensors are searched for the one that does. That way a controller left
    /// pointing at the wrong tag shows the wrong tag's name instead of the name we assumed.
    /// </summary>
    private static string? TankSensorName(VictronValues victron, int? instance, double? reportedF)
    {
        const double toleranceF = 0.5;

        if (reportedF is not { } reported)
        {
            return SensorName(victron, instance);
        }

        if (instance is not null
            && victron.Fahrenheit($"temperature/{instance}/Temperature") is { } hinted
            && Math.Abs(hinted - reported) <= toleranceF)
        {
            return SensorName(victron, instance);
        }

        string? match = null;
        foreach (var candidate in victron.Instances("temperature"))
        {
            if (victron.Fahrenheit($"temperature/{candidate}/Temperature") is not { } value
                || Math.Abs(value - reported) > toleranceF)
            {
                continue;
            }

            if (match is not null)
            {
                // Two sensors sitting at the same temperature: better to say nothing than to guess.
                return null;
            }

            match = candidate;
        }

        return match is null ? null : SensorName(victron, int.Parse(match));
    }

    /// <summary>
    /// Both Pi controllers follow a Cerbo BLE sensor by instance number, which can change when a tag is
    /// re-paired. Showing the sensor's name is what would make that visible.
    /// </summary>
    private static string? SensorName(VictronValues victron, int? instance)
    {
        if (instance is null)
        {
            return null;
        }

        var name = victron.Text($"temperature/{instance}/CustomName");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return victron.Text($"temperature/{instance}/DeviceName");
    }
}
