using System.Text.Json;

namespace RvMonitor.Server.Sources.DieselHeater;

/// <summary>
/// The diesel heater manager's published contract. It is a peer service rather than a device: it owns
/// the heater, and the dashboard only reads its status and edits its settings.
/// </summary>
public sealed record HeaterStatusDto(
    DateTimeOffset? AsOf,
    bool Enabled,
    bool Away,
    string? Activity,
    DateTimeOffset? ActivitySince,
    bool Rationing,
    HeaterCabinDto? Cabin,
    double? OutsideTemperatureF,
    double? IntakeTemperatureF,
    double? PanelTemperatureF,
    HeaterDeviceDto? Heater,
    HeaterWarmUpPlanDto? WarmUpPlan,
    HeaterWindowDto? Hold,
    HeaterWindowDto? ManualOverride,
    HeaterUserControlDto? UserControl,
    HeaterFaultsDto? Faults,
    HeaterFuelDto? Fuel,
    double? BatterySoc,
    HeatModelDto? HeatModel,
    bool ClockSynchronized,
    string? LastError,
    DateTimeOffset? LastErrorAt);

public sealed record HeaterCabinDto(double? TemperatureF, string? Source);

public sealed record HeaterDeviceDto(
    bool Reachable,
    bool On,
    string? RunState,
    int? HeatLevel,
    string? Mode,
    int? FaultCode,
    int? LastFaultCode,
    double? SupplyVoltage);

public sealed record HeaterWarmUpPlanDto(
    DateTimeOffset? WakeAt,
    double? TargetF,
    DateTimeOffset? ReachBy,
    DateTimeOffset? StartAt,
    int? HeatLevelCap,
    IReadOnlyList<HeaterWarmUpLevelDto>? Levels,
    double? EstimatedFuelGal,
    bool ExtraLearningMargin,
    bool Reachable);

public sealed record HeaterWarmUpLevelDto(DateTimeOffset From, int HeatLevel);

public sealed record HeaterWindowDto(DateTimeOffset? StartedAt, DateTimeOffset? EndsAt);

/// <summary>
/// Someone asked the manager to run the heater a particular way — on at a Heat Level, or off — until
/// <c>endsAt</c>. Null in the status outside User Control. <c>heatLevel</c> is null when <c>on</c> is false.
/// </summary>
public sealed record HeaterUserControlDto(bool? On, int? HeatLevel, DateTimeOffset? StartedAt, DateTimeOffset? EndsAt);

public sealed record HeaterFaultsDto(int RetriesUsed, DateTimeOffset? NextRetryAt);

public sealed record HeaterFuelDto(
    double? SenderLevelPct,
    string? TransferPumpState,
    bool TransferPumpKnown,
    double? FuelDepthCm,
    double? AuxTankGal,
    bool FuelDepthExtrapolated,
    double? FuelConsumedGal,
    DateTimeOffset? FuelConsumedSince,
    int CalibrationPoints,
    double? FuelUseFactor);

public sealed record HeatModelDto(
    int WarmUpsLearned,
    DateTimeOffset? FittedAt,
    int? MinutesLearned,
    double? LossPerMinute,
    IReadOnlyList<double>? GainPerMinuteF,
    double? StartDelayMins);

public sealed record HeaterConfigDto(
    bool Enabled,
    double MinimumTemperatureF,
    double HysteresisF,
    int FaultRetries,
    HeaterWakeTargetDto? WakeTarget,
    int HoldLimitMins,
    int WarmUpMarginMins);

public sealed record HeaterWakeTargetDto(string? Time, double TemperatureF);

/// <summary>An event as published. The extra fields differ per type, so they stay as raw JSON.</summary>
public sealed record HeaterEventDto(DateTimeOffset At, string Type, JsonElement Raw);

public sealed record HeaterCommandResultDto(string? RequestId, bool Success, string? Error);

public sealed record HeaterConfigResultDto(
    string? RequestId,
    bool Success,
    IReadOnlyList<string>? Errors,
    HeaterConfigDto? Config);
