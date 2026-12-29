namespace RvMonitor.Server.Model;

/// <summary>
/// Everything the dashboard shows, composed from the sources. Every section is nullable and every
/// figure inside it may be null: a source that has said nothing yet must render as an empty state, never
/// as a zero. Records give us value equality, which is how the store decides whether a push is warranted.
/// </summary>
public sealed record RvState(
    DateTimeOffset AsOf,
    IReadOnlyDictionary<string, SourceHealth> Sources,
    BatteryState? Battery,
    DcSystemState? DcSystem,
    PvState? Pv,
    InverterState? Inverter,
    AcLoadsState? AcLoads,
    AcInputState? AcInput,
    GeneratorState? Generator,
    IReadOnlyList<TemperatureSensor> Temperatures,
    CirculateState? Circulate,
    TankHeatState? TankHeat,
    FuelPumpState? FuelPump,
    DieselHeaterState? DieselHeater);

/// <summary>Connection state of one source. "stale" means connected but the data has aged out.</summary>
public sealed record SourceHealth(
    string Key,
    string Name,
    string Detail,
    string Status,
    DateTimeOffset? LastMessageAt)
{
    public const string Online = "online";
    public const string Stale = "stale";
    public const string Offline = "offline";
}

public sealed record BatteryState(
    double? Soc,
    double? Voltage,
    double? Current,
    double? Power,
    double? ConsumedAh,
    double? CapacityAh,
    int? TimeToGoSecs,
    string? State,
    double? StarterVoltage,
    bool StarterAlarm,
    IReadOnlyList<AlarmState> Alarms);

/// <summary>Level is "ok", "warning" or "alarm" — the Victron 0/1/2 scale in the design's words.</summary>
public sealed record AlarmState(string Key, string Name, string Level);

public sealed record DcSystemState(double? Power, double? Current);

public sealed record PvState(double? Power, double? Current, IReadOnlyList<PvChargerState> Chargers);

public sealed record PvChargerState(
    string Id,
    string Name,
    double? Power,
    double? PvVoltage,
    double? Current,
    string? Stage,
    int? ErrorCode,
    double? YieldTodayKwh,
    double? MaxPowerTodayW);

public sealed record InverterState(
    string? Product,
    string? Mode,
    string? State,
    double? DcPower,
    bool L2PassthruOnly,
    IReadOnlyList<AlarmState> Alarms);

public sealed record AcLoadsState(double? Power, AcLegState? L1, AcLegState? L2, double? Frequency);

public sealed record AcLegState(double? Power, double? Voltage, double? Current);

/// <summary>
/// Shore and the generator share one input through a transfer switch, so <see cref="Source"/> is derived:
/// the Cerbo always reports "shore" and the generator's own state is what tells them apart.
/// </summary>
public sealed record AcInputState(
    string Source,
    bool Connected,
    double? Power,
    AcLegState? L1,
    AcLegState? L2,
    double? Voltage,
    double? Frequency,
    double? CurrentLimitA);

public sealed record GeneratorState(
    string State,
    string? RunningBy,
    bool StartedByAutoStart,
    int? RuntimeSecs,
    int? TodayRuntimeSecs,
    double? TotalRuntimeHours,
    DateTimeOffset? LastStartAt,
    int? ManualTimerSecs,
    bool ManualStart,
    bool AutoStartEnabled,
    double? AutoStartSoc,
    double? AutoStopSoc,
    bool QuietHours,
    int? ErrorCode,
    bool CanStart,
    bool CanStop);

public sealed record TemperatureSensor(
    string Id,
    string Name,
    double? TempF,
    double? Humidity,
    double? PressureHpa,
    double? SensorBatteryV,
    bool LowBattery,
    bool Reporting,
    DateTimeOffset? LastReadingAt);

public sealed record CirculateState(
    double? TempF,
    DateTimeOffset? TempReadAt,
    string? SensorName,
    int? ActiveStage,
    bool ValveOpen,
    DateTimeOffset? LastCirculationAt,
    int? LastCirculationDurationSecs,
    DateTimeOffset? NextCirculationAt,
    string? LastError,
    DateTimeOffset? LastErrorAt,
    DateTimeOffset? StartedAt,
    IReadOnlyList<CirculateStage> Stages);

public sealed record CirculateStage(string Name, int ThresholdF, int EveryMins, int DurationSecs);

/// <param name="TempF">The reading the controller is acting on, or null with none — never a stale last value.</param>
/// <param name="TemperatureSource">
/// "outside" normally, since the thresholds act on the Outside sensor; "tanks" when that has stopped and the Tanks
/// sensor is standing in; or null when neither reads and the controller is holding the heaters on. Whether there is
/// a reading is decided from this, never from <see cref="TempF"/>.
/// </param>
public sealed record TankHeatState(
    double? TempF,
    string? TemperatureSource,
    DateTimeOffset? TemperatureReadAt,
    string? SensorName,
    bool? RelayOn,
    DateTimeOffset? RelayChangedAt,
    double? OnHours30d,
    double? OnPercent30d,
    double? OnBelowF,
    double? OffAboveF,
    TankHeatOverride? Override,
    IReadOnlyList<TankHeatEvent> RecentEvents);

/// <summary>
/// The relay held <see cref="Mode"/> ("on" or "off") until <see cref="EndsAt"/>, whatever the thresholds say.
/// An "off" override still ends by itself if the reading in force falls to the controller's 33 °F freeze floor.
/// </summary>
public sealed record TankHeatOverride(string Mode, DateTimeOffset StartedAt, DateTimeOffset EndsAt);

public sealed record TankHeatEvent(DateTimeOffset At, bool IsOn, double? TempF);

public sealed record FuelPumpState(
    double? LevelPct,
    double? RawLevelPct,
    bool PumpOn,
    string State,
    bool Manual,
    bool Failsafe,
    DateTimeOffset? StateSince,
    int? ManualRunSecs,
    int ManualRunLimitSecs);

/// <summary>
/// The diesel heater manager is a peer service, not a device: this mirrors its published status and
/// settings. The dashboard shows it and edits its settings; it never commands the heater itself.
/// </summary>
public sealed record DieselHeaterState(
    DateTimeOffset? AsOf,
    bool Enabled,
    bool Away,
    string Activity,
    DateTimeOffset? ActivitySince,
    bool Rationing,
    CabinReading? Cabin,
    double? OutsideTemperatureF,
    double? IntakeTemperatureF,
    double? PanelTemperatureF,
    HeaterReading? Heater,
    WarmUpPlan? WarmUpPlan,
    HoldWindow? Hold,
    HoldWindow? ManualOverride,
    UserControlState? UserControl,
    FaultState? Faults,
    HeaterFuelState? Fuel,
    double? BatterySoc,
    HeatModelState? HeatModel,
    /// <summary>Null when we have settings but no status yet, and so cannot say either way.</summary>
    bool? ClockSynchronized,
    string? LastError,
    DateTimeOffset? LastErrorAt,
    DieselHeaterSettings? Settings,
    IReadOnlyList<HeaterEvent> RecentEvents);

public sealed record CabinReading(double? TemperatureF, string Source);

public sealed record HeaterReading(
    bool Reachable,
    bool On,
    string RunState,
    int? HeatLevel,
    string? Mode,
    int? FaultCode,
    int? LastFaultCode,
    double? SupplyVoltage);

public sealed record WarmUpPlan(
    DateTimeOffset? WakeAt,
    double? TargetF,
    DateTimeOffset? ReachBy,
    DateTimeOffset? StartAt,
    int? HeatLevelCap,
    IReadOnlyList<WarmUpLevel> Levels,
    double? EstimatedFuelGal,
    bool ExtraLearningMargin,
    bool Reachable);

public sealed record WarmUpLevel(DateTimeOffset From, int HeatLevel);

public sealed record HoldWindow(DateTimeOffset? StartedAt, DateTimeOffset? EndsAt);

/// <summary>
/// The manager running the heater the way someone asked — on at <see cref="HeatLevel"/>, or held off —
/// until <see cref="EndsAt"/>. <see cref="HeatLevel"/> is null when <see cref="On"/> is false.
/// </summary>
public sealed record UserControlState(bool On, int? HeatLevel, DateTimeOffset StartedAt, DateTimeOffset EndsAt);

public sealed record FaultState(int RetriesUsed, DateTimeOffset? NextRetryAt);

public sealed record HeaterFuelState(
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

public sealed record HeatModelState(
    int WarmUpsLearned,
    DateTimeOffset? FittedAt,
    int? MinutesLearned,
    double? LossPerMinute,
    IReadOnlyList<double> GainPerMinuteF,
    double? StartDelayMins);

public sealed record DieselHeaterSettings(
    bool Enabled,
    double MinimumTemperatureF,
    double HysteresisF,
    int FaultRetries,
    WakeTargetSettings WakeTarget,
    int HoldLimitMins,
    int WarmUpMarginMins);

public sealed record WakeTargetSettings(string Time, double TemperatureF);

/// <param name="CabinTemperatureF">The Cabin Temperature when it happened, or null when no sensor could give one.</param>
public sealed record HeaterEvent(DateTimeOffset At, string Type, string Sentence, string Tone, double? CabinTemperatureF);
