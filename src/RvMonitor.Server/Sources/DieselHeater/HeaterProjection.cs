using RvMonitor.Server.Model;

namespace RvMonitor.Server.Sources.DieselHeater;

/// <summary>
/// Maps the manager's payloads onto the dashboard's model, translating its identifiers into the design's
/// vocabulary — "Warm-up", "Manual Override", "User Control", "Fault Lockout" — which the UI then uses
/// verbatim.
/// </summary>
public static class HeaterProjection
{
    /// <summary>The heater reports 99 when it has no fault. See HeaterStatus.NoFaultCode in the manager.</summary>
    public const int NoFaultCode = 99;

    private static readonly IReadOnlyDictionary<string, string> Activities =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["minimum"] = "Minimum",
            ["warmUp"] = "Warm-up",
            ["hold"] = "Hold",
            ["manualOverride"] = "Manual Override",
            // Not a kind of Manual Override: that is someone using the heater's own controls, which the
            // manager cannot see coming and stands down for. This is someone asking the manager, which then
            // runs the heater itself and keeps protecting the Minimum Temperature.
            ["userControl"] = "User Control",
            ["faultLockout"] = "Fault Lockout",
            ["disabled"] = "Disabled",
        };

    private static readonly IReadOnlyDictionary<string, string> RunStates =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["stopped"] = "Stopped",
            ["starting"] = "Starting",
            ["heating"] = "Heating",
            ["stopping"] = "Stopping",
            ["ventilateStarting"] = "Ventilate starting",
            ["ventilateStopping"] = "Ventilate stopping",
        };

    private static readonly IReadOnlyDictionary<string, string> Modes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["manual"] = "Manual",
            ["thermostat"] = "Thermostat",
            ["fan"] = "Fan",
        };

    private static readonly IReadOnlyDictionary<string, string> CabinSources =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ruuvi"] = "Ruuvi",
            ["panel"] = "Panel",
            ["unavailable"] = "unavailable",
        };

    /// <summary>
    /// The manager serializes its TransferPump enum camelCase: Idle, Pumping, ShortWait, LongWait,
    /// Manual, Failsafe. The two waits are exactly the states Rationing is about, so they get the same
    /// plain wording the fuel screen uses.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> TransferPumpStates =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["idle"] = "Idle",
            ["pumping"] = "Pumping",
            ["shortWait"] = "Waiting to retry (1 h)",
            ["longWait"] = "Waiting to retry (6 h)",
            ["manual"] = "Manual",
            ["failsafe"] = "Fail-safe tripped",
        };

    public static DieselHeaterState? Project(
        HeaterStatusDto? status,
        HeaterConfigDto? config,
        IReadOnlyList<HeaterEvent> events)
    {
        if (status is null && config is null)
        {
            return null;
        }

        var settings = config is null
            ? null
            : new DieselHeaterSettings(
                config.Enabled,
                config.MinimumTemperatureF,
                config.HysteresisF,
                config.FaultRetries,
                new WakeTargetSettings(config.WakeTarget?.Time ?? "07:30", config.WakeTarget?.TemperatureF ?? 67),
                config.HoldLimitMins,
                config.WarmUpMarginMins);

        if (status is null)
        {
            // Settings without a status: everything else stays empty rather than inventing a state.
            // Clock state is unknown without a status, and null is how the UI knows not to claim either way.
            return new DieselHeaterState(
                null, settings?.Enabled ?? false, false, "Unknown", null, false, null, null, null, null, null,
                null, null, null, null, null, null, null, null, ClockSynchronized: null, null, null, settings,
                events);
        }

        return new DieselHeaterState(
            status.AsOf,
            status.Enabled,
            status.Away,
            Activities.GetValueOrDefault(status.Activity ?? "", status.Activity ?? "Unknown"),
            status.ActivitySince,
            status.Rationing,
            status.Cabin is null
                ? null
                : new CabinReading(
                    status.Cabin.TemperatureF,
                    CabinSources.GetValueOrDefault(status.Cabin.Source ?? "", status.Cabin.Source ?? "unavailable")),
            status.OutsideTemperatureF,
            status.IntakeTemperatureF,
            status.PanelTemperatureF,
            status.Heater is null
                ? null
                : new HeaterReading(
                    status.Heater.Reachable,
                    status.Heater.On,
                    RunStates.GetValueOrDefault(status.Heater.RunState ?? "", status.Heater.RunState ?? "Unknown"),
                    status.Heater.HeatLevel,
                    status.Heater.Mode is { } mode ? Modes.GetValueOrDefault(mode, mode) : null,
                    // 99 is the heater's "no fault" code, and its normal idle value. Passing it through
                    // would put "fault code 99" on screen whenever nothing is wrong.
                    status.Heater.FaultCode == NoFaultCode ? null : status.Heater.FaultCode,
                    status.Heater.LastFaultCode,
                    status.Heater.SupplyVoltage),
            status.WarmUpPlan is null
                ? null
                : new WarmUpPlan(
                    status.WarmUpPlan.WakeAt,
                    status.WarmUpPlan.TargetF,
                    status.WarmUpPlan.ReachBy,
                    status.WarmUpPlan.StartAt,
                    status.WarmUpPlan.HeatLevelCap,
                    [.. (status.WarmUpPlan.Levels ?? []).Select(l => new WarmUpLevel(l.From, l.HeatLevel))],
                    status.WarmUpPlan.EstimatedFuelGal,
                    status.WarmUpPlan.ExtraLearningMargin,
                    status.WarmUpPlan.Reachable),
            status.Hold is null ? null : new HoldWindow(status.Hold.StartedAt, status.Hold.EndsAt),
            status.ManualOverride is null
                ? null
                : new HoldWindow(status.ManualOverride.StartedAt, status.ManualOverride.EndsAt),
            UserControl(status.UserControl),
            status.Faults is null ? null : new FaultState(status.Faults.RetriesUsed, status.Faults.NextRetryAt),
            status.Fuel is null
                ? null
                : new HeaterFuelState(
                    status.Fuel.SenderLevelPct,
                    TransferPumpStates.GetValueOrDefault(
                        status.Fuel.TransferPumpState ?? "", status.Fuel.TransferPumpState ?? "Unknown"),
                    status.Fuel.TransferPumpKnown,
                    status.Fuel.FuelDepthCm,
                    status.Fuel.AuxTankGal,
                    status.Fuel.FuelDepthExtrapolated,
                    status.Fuel.FuelConsumedGal,
                    status.Fuel.FuelConsumedSince,
                    status.Fuel.CalibrationPoints,
                    status.Fuel.FuelUseFactor),
            status.BatterySoc,
            status.HeatModel is null
                ? null
                : new HeatModelState(
                    status.HeatModel.WarmUpsLearned,
                    status.HeatModel.FittedAt,
                    status.HeatModel.MinutesLearned,
                    status.HeatModel.LossPerMinute,
                    status.HeatModel.GainPerMinuteF ?? [],
                    status.HeatModel.StartDelayMins),
            status.ClockSynchronized,
            status.LastError,
            status.LastErrorAt,
            settings,
            events);
    }

    /// <summary>
    /// User Control as the contract defines it, saying on or off and with both times — every User Control
    /// ends, so one without an end, or without saying which way, is not one the UI can describe honestly. A
    /// Heat Level is only carried while the heater is meant to be on: a level beside "held off" would read
    /// as the heater running.
    /// </summary>
    private static UserControlState? UserControl(HeaterUserControlDto? dto) =>
        dto is { On: { } on, StartedAt: { } startedAt, EndsAt: { } endsAt }
            ? new UserControlState(on, on ? dto.HeatLevel : null, startedAt, endsAt)
            : null;
}
