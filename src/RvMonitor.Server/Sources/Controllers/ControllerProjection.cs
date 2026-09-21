using System.Text.Json;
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

        var source = TemperatureSource(status);
        // With no reading from either sensor the controller still publishes its last value, for compatibility.
        // Passing it on is exactly what used to put a frozen number on the panel as if it were live.
        var reading = source is null ? null : status?.CurrentTemperatureF;

        return new TankHeatState(
            reading,
            source,
            source is null ? null : status?.TemperatureReadAt,
            TankSensorName(victron, sensorInstance, reading),
            status?.RelayIsOn,
            status?.RelayChangedAt,
            status?.MonthlyOnHours,
            status?.MonthlyOnPercent,
            config?.TempThresholdDegF,
            config?.TempThresholdOffDegF,
            Override(status?.Override),
            [.. events.Select(e => new TankHeatEvent(e.Timestamp, e.IsOn, e.TemperatureF))]);
    }

    /// <summary>
    /// How far a reading may trail the status carrying it before it is not believed. The controller gives up
    /// on a reading within about two and a half minutes by its own rules, so this is well clear of anything it
    /// would still act on.
    /// </summary>
    public static readonly TimeSpan StuckReadingAfter = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Which sensor the controller is acting on. A controller from before the fallback leaves the key out, and
    /// is reading the Tanks sensor as it always has; an explicit null is a controller with no reading at all.
    /// A value nobody agreed on is not taken for the Tanks sensor, since that is the one reading the freeze
    /// alarm believes.
    /// </summary>
    private static string? TemperatureSource(TankHeatStatusDto? status)
    {
        if (status is null)
        {
            return null;
        }

        var named = status.TemperatureSource.ValueKind switch
        {
            JsonValueKind.Undefined => "tanks",
            JsonValueKind.String => status.TemperatureSource.GetString()?.ToLowerInvariant() switch
            {
                "tanks" => "tanks",
                "outside" => "outside",
                _ => null,
            },
            _ => null,
        };

        // The controller republishes every 60 s with a fresh asOf even when its reading has stuck, so a status
        // can be current while the temperature in it is not. Both times come from the Pi's own clock, so its
        // missing real-time clock cannot skew the comparison. A reading this far behind is no reading at all.
        return named is not null
               && status is { AsOf: { } asOf, TemperatureReadAt: { } readAt }
               && asOf - readAt > StuckReadingAfter
            ? null
            : named;
    }

    /// <summary>
    /// The override as the contract defines it: "on" or "off", with both times. Anything else is not
    /// presented as an override, because the UI's reading of it — above all the warning that the heaters
    /// are being held off — would then rest on a shape it does not understand.
    /// </summary>
    private static TankHeatOverride? Override(TankHeatOverrideDto? dto)
    {
        if (dto is not { StartedAt: { } startedAt, EndsAt: { } endsAt })
        {
            return null;
        }

        return dto.Mode?.ToLowerInvariant() switch
        {
            "on" => new TankHeatOverride("on", startedAt, endsAt),
            "off" => new TankHeatOverride("off", startedAt, endsAt),
            _ => null,
        };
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
