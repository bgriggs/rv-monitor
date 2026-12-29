/** Mirrors RvMonitor.Server.Model.RvState. Anything the devices can be silent about is nullable, and the
 *  UI must render those as an empty state rather than as a zero. */

export type SourceStatus = 'online' | 'stale' | 'offline';
export type AlarmLevel = 'ok' | 'warning' | 'alarm';

export interface SourceHealth {
  key: string;
  name: string;
  detail: string;
  status: SourceStatus;
  lastMessageAt: string | null;
}

export interface AlarmState {
  key: string;
  name: string;
  level: AlarmLevel;
}

export interface BatteryState {
  soc: number | null;
  voltage: number | null;
  current: number | null;
  power: number | null;
  consumedAh: number | null;
  capacityAh: number | null;
  timeToGoSecs: number | null;
  state: string | null;
  starterVoltage: number | null;
  starterAlarm: boolean;
  alarms: AlarmState[];
}

export interface DcSystemState {
  power: number | null;
  current: number | null;
}

export interface PvChargerState {
  id: string;
  name: string;
  power: number | null;
  pvVoltage: number | null;
  current: number | null;
  stage: string | null;
  errorCode: number | null;
  yieldTodayKwh: number | null;
  maxPowerTodayW: number | null;
}

export interface PvState {
  power: number | null;
  current: number | null;
  chargers: PvChargerState[];
}

export interface InverterState {
  product: string | null;
  mode: string | null;
  state: string | null;
  dcPower: number | null;
  l2PassthruOnly: boolean;
  alarms: AlarmState[];
}

export interface AcLegState {
  power: number | null;
  voltage: number | null;
  current: number | null;
}

export interface AcLoadsState {
  power: number | null;
  l1: AcLegState | null;
  l2: AcLegState | null;
  frequency: number | null;
}

export interface AcInputState {
  source: string;
  connected: boolean;
  power: number | null;
  l1: AcLegState | null;
  l2: AcLegState | null;
  voltage: number | null;
  frequency: number | null;
  currentLimitA: number | null;
}

export interface GeneratorState {
  state: string;
  runningBy: string | null;
  startedByAutoStart: boolean;
  runtimeSecs: number | null;
  todayRuntimeSecs: number | null;
  totalRuntimeHours: number | null;
  lastStartAt: string | null;
  manualTimerSecs: number | null;
  manualStart: boolean;
  autoStartEnabled: boolean;
  autoStartSoc: number | null;
  autoStopSoc: number | null;
  quietHours: boolean;
  errorCode: number | null;
  canStart: boolean;
  canStop: boolean;
}

export interface TemperatureSensor {
  id: string;
  name: string;
  tempF: number | null;
  humidity: number | null;
  pressureHpa: number | null;
  sensorBatteryV: number | null;
  lowBattery: boolean;
  reporting: boolean;
  lastReadingAt: string | null;
}

export interface CirculateStage {
  name: string;
  thresholdF: number;
  everyMins: number;
  durationSecs: number;
}

export interface CirculateState {
  tempF: number | null;
  tempReadAt: string | null;
  sensorName: string | null;
  activeStage: number | null;
  valveOpen: boolean;
  lastCirculationAt: string | null;
  lastCirculationDurationSecs: number | null;
  nextCirculationAt: string | null;
  lastError: string | null;
  lastErrorAt: string | null;
  startedAt: string | null;
  stages: CirculateStage[];
}

export interface TankHeatEvent {
  at: string;
  isOn: boolean;
  tempF: number | null;
}

/** The relay held on or off until `endsAt`, whatever the thresholds say. An "off" one still ends by itself
 *  if the reading in force falls to the controller's 33 °F freeze floor. */
export interface TankHeatOverride {
  mode: 'on' | 'off';
  startedAt: string;
  endsAt: string;
}

export interface TankHeatState {
  /** The reading the controller is acting on, or null with none — never a stale last value. */
  tempF: number | null;
  /**
   * "outside" normally, since the thresholds act on the Outside sensor; "tanks" when that has stopped and the
   * Tanks sensor is standing in; null when neither reads and the controller is holding the heaters on. Whether
   * there is a reading is decided from this, never from `tempF`.
   */
  temperatureSource: 'tanks' | 'outside' | null;
  temperatureReadAt: string | null;
  sensorName: string | null;
  relayOn: boolean | null;
  relayChangedAt: string | null;
  onHours30d: number | null;
  onPercent30d: number | null;
  onBelowF: number | null;
  offAboveF: number | null;
  /** Null while the controller is following its thresholds. */
  override: TankHeatOverride | null;
  recentEvents: TankHeatEvent[];
}

export interface FuelPumpState {
  levelPct: number | null;
  rawLevelPct: number | null;
  pumpOn: boolean;
  state: string;
  manual: boolean;
  failsafe: boolean;
  stateSince: string | null;
  manualRunSecs: number | null;
  manualRunLimitSecs: number;
}

export interface CabinReading {
  temperatureF: number | null;
  source: string;
}

export interface HeaterReading {
  reachable: boolean;
  on: boolean;
  runState: string;
  heatLevel: number | null;
  mode: string | null;
  faultCode: number | null;
  lastFaultCode: number | null;
  supplyVoltage: number | null;
}

export interface WarmUpLevel {
  from: string;
  heatLevel: number;
}

export interface WarmUpPlan {
  wakeAt: string | null;
  targetF: number | null;
  reachBy: string | null;
  startAt: string | null;
  heatLevelCap: number | null;
  levels: WarmUpLevel[];
  estimatedFuelGal: number | null;
  extraLearningMargin: boolean;
  reachable: boolean;
}

export interface HoldWindow {
  startedAt: string | null;
  endsAt: string | null;
}

/** The manager running the heater the way someone asked, until `endsAt`. `heatLevel` is null when held off. */
export interface UserControlState {
  on: boolean;
  heatLevel: number | null;
  startedAt: string;
  endsAt: string;
}

export interface FaultState {
  retriesUsed: number;
  nextRetryAt: string | null;
}

export interface HeaterFuelState {
  senderLevelPct: number | null;
  transferPumpState: string | null;
  transferPumpKnown: boolean;
  fuelDepthCm: number | null;
  auxTankGal: number | null;
  /** True when the Sender Level is outside the measured points, so the depth follows their slope. */
  fuelDepthExtrapolated: boolean;
  fuelConsumedGal: number | null;
  fuelConsumedSince: string | null;
  calibrationPoints: number;
  fuelUseFactor: number | null;
}

export interface HeatModelState {
  warmUpsLearned: number;
  fittedAt: string | null;
  minutesLearned: number | null;
  lossPerMinute: number | null;
  gainPerMinuteF: number[];
  startDelayMins: number | null;
}

export interface WakeTargetSettings {
  time: string;
  temperatureF: number;
}

export interface DieselHeaterSettings {
  enabled: boolean;
  minimumTemperatureF: number;
  hysteresisF: number;
  faultRetries: number;
  wakeTarget: WakeTargetSettings;
  holdLimitMins: number;
  warmUpMarginMins: number;
}

export interface HeaterEvent {
  at: string;
  type: string;
  sentence: string;
  tone: string;
  /** The Cabin Temperature when it happened; null when no sensor could give one. */
  cabinTemperatureF: number | null;
}

export interface DieselHeaterState {
  asOf: string | null;
  enabled: boolean;
  away: boolean;
  activity: string;
  activitySince: string | null;
  rationing: boolean;
  cabin: CabinReading | null;
  outsideTemperatureF: number | null;
  intakeTemperatureF: number | null;
  panelTemperatureF: number | null;
  heater: HeaterReading | null;
  warmUpPlan: WarmUpPlan | null;
  hold: HoldWindow | null;
  manualOverride: HoldWindow | null;
  /** Null outside User Control. */
  userControl: UserControlState | null;
  faults: FaultState | null;
  fuel: HeaterFuelState | null;
  batterySoc: number | null;
  heatModel: HeatModelState | null;
  clockSynchronized: boolean | null;
  lastError: string | null;
  lastErrorAt: string | null;
  settings: DieselHeaterSettings | null;
  recentEvents: HeaterEvent[];
}

export interface RvState {
  asOf: string;
  sources: Record<string, SourceHealth>;
  battery: BatteryState | null;
  dcSystem: DcSystemState | null;
  pv: PvState | null;
  inverter: InverterState | null;
  acLoads: AcLoadsState | null;
  acInput: AcInputState | null;
  generator: GeneratorState | null;
  temperatures: TemperatureSensor[];
  circulate: CirculateState | null;
  tankHeat: TankHeatState | null;
  fuelPump: FuelPumpState | null;
  dieselHeater: DieselHeaterState | null;
}

/**
 * True when the tank controller has reported, and what it reported is that it has no current reading — so it
 * is holding the heat on, or acting on a reading the server judged stuck. Decided from `temperatureSource`,
 * never from `tempF`. A controller that has not reported at all yet (`relayOn` still null, with only its
 * settings in) is not "not reading": nothing is known either way, and saying the heaters are off would be a
 * claim with nothing behind it.
 */
export function tankNotReading(tank: TankHeatState | null | undefined): boolean {
  return !!tank && tank.relayOn !== null && tank.temperatureSource === null;
}

/** Source keys, matching RvMonitor.Server.Sources.SourceKeys. */
export const SOURCE = {
  victron: 'victron',
  circulate: 'circ',
  tankHeat: 'tank',
  fuelPump: 'fuel',
  dieselHeater: 'heater',
  energyMonitor: 'energy',
} as const;
