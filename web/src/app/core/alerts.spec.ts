import { describe, expect, it } from 'vitest';
import { deriveAlerts, navDots } from './alerts';
import { RvState, SourceStatus } from './models';

const NOW = Date.parse('2026-09-16T12:00:00Z');

function state(overrides: Partial<RvState> = {}): RvState {
  return {
    asOf: '2026-09-16T12:00:00Z',
    sources: {
      victron: { key: 'victron', name: 'Victron system', detail: '', status: 'online', lastMessageAt: null },
      circ: { key: 'circ', name: 'Circulation controller', detail: '', status: 'online', lastMessageAt: null },
      tank: { key: 'tank', name: 'Tank heater controller', detail: '', status: 'online', lastMessageAt: null },
      fuel: { key: 'fuel', name: 'Fuel pump controller', detail: '', status: 'online', lastMessageAt: null },
      heater: { key: 'heater', name: 'Diesel heater manager', detail: '', status: 'online', lastMessageAt: null },
      energy: { key: 'energy', name: 'Emporia energy monitor', detail: '', status: 'online', lastMessageAt: null },
    },
    battery: null,
    dcSystem: null,
    pv: null,
    inverter: null,
    acLoads: null,
    acInput: null,
    generator: null,
    temperatures: [],
    circulate: null,
    tankHeat: null,
    fuelPump: null,
    dieselHeater: null,
    ...overrides,
  };
}

const allOnline = () => 'online' as SourceStatus;

describe('deriveAlerts', () => {
  it('says nothing when nothing is wrong', () => {
    expect(deriveAlerts(state(), allOnline, NOW)).toEqual([]);
  });

  it('raises the standing starter-battery alarm without a minus zero', () => {
    const alerts = deriveAlerts(
      state({
        battery: {
          soc: 99.7, voltage: 13.4, current: 0.4, power: 5, consumedAh: -1.6, capacityAh: 600,
          timeToGoSecs: null, state: 'Idle', starterVoltage: -0.01, starterAlarm: true, alarms: [],
        },
      }),
      allOnline,
      NOW,
    );

    expect(alerts).toHaveLength(1);
    expect(alerts[0].tone).toBe('alarm');
    expect(alerts[0].detail).toContain('0.0 V');
    expect(alerts[0].detail).not.toContain('-0.0');
  });

  it('raises the pump fail-safe as an alarm', () => {
    const alerts = deriveAlerts(
      state({
        fuelPump: {
          levelPct: 12.4, rawLevelPct: 12.4, pumpOn: false, state: 'Fail-safe tripped', manual: true,
          failsafe: true, stateSince: null, manualRunSecs: null, manualRunLimitSecs: 150,
        },
      }),
      allOnline,
      NOW,
    );

    expect(alerts[0].key).toBe('pump-failsafe');
    expect(alerts[0].tone).toBe('alarm');
    expect(alerts[0].area).toBe('fuel');
  });

  it('raises every source that is not online', () => {
    const statusOf = (key: string): SourceStatus => (key === 'circ' ? 'offline' : key === 'tank' ? 'stale' : 'online');
    const alerts = deriveAlerts(state(), statusOf, NOW);

    expect(alerts.map((a) => a.key)).toEqual(['source-circ', 'source-tank']);
    expect(alerts.every((a) => a.tone === 'stale')).toBe(true);
    expect(alerts[0].detail).toContain('offline');
  });

  it('says the energy monitor may need its power cycled when it drops off the network', () => {
    const base = state();
    const sources = { ...base.sources, energy: { ...base.sources['energy'], lastMessageAt: '2026-09-16T11:50:00Z' } };
    const statusOf = (key: string): SourceStatus => (key === 'energy' ? 'offline' : 'online');
    const alerts = deriveAlerts({ ...base, sources }, statusOf, NOW);

    expect(alerts).toEqual([
      {
        key: 'energy-offline',
        label: 'Emporia offline',
        detail: 'may need a power cycle — last heard 10 min ago',
        tone: 'warn',
        area: 'health',
      },
    ]);
  });

  it('puts the energy monitor after freeze warnings and before sensor batteries', () => {
    const statusOf = (key: string): SourceStatus => (key === 'energy' ? 'offline' : 'online');
    const alerts = deriveAlerts(
      state({
        circulate: {
          tempF: 30, tempReadAt: null, sensorName: null, activeStage: null, valveOpen: false,
          lastCirculationAt: null, lastCirculationDurationSecs: null, nextCirculationAt: null,
          lastError: 'valve did not open', lastErrorAt: null, startedAt: null, stages: [],
        },
        temperatures: [
          { id: 't/1', name: 'Ruuvi 0164', tempF: null, humidity: null, pressureHpa: null, sensorBatteryV: null, lowBattery: false, reporting: false, lastReadingAt: null },
        ],
      }),
      statusOf,
      NOW,
    );

    expect(alerts.map((a) => a.key)).toEqual(['circ-error', 'energy-offline', 'sensor-t/1']);
  });

  it('separates a sensor that stopped reporting from one with a low battery', () => {
    const alerts = deriveAlerts(
      state({
        temperatures: [
          { id: 't/1', name: 'Ruuvi 0164', tempF: null, humidity: null, pressureHpa: null, sensorBatteryV: null, lowBattery: false, reporting: false, lastReadingAt: null },
          { id: 't/2', name: 'Diesel Heater Compartment', tempF: 70.3, humidity: 43, pressureHpa: null, sensorBatteryV: 2.48, lowBattery: true, reporting: true, lastReadingAt: null },
        ],
      }),
      allOnline,
      NOW,
    );

    expect(alerts.map((a) => a.detail)).toEqual(['paired, not reporting', 'sensor battery low']);
    expect(alerts.every((a) => a.area === 'temps')).toBe(true);
  });

  it('raises the heater states the design calls out', () => {
    const heater = {
      asOf: null, enabled: false, away: false, activity: 'Manual Override', activitySince: null,
      rationing: true, cabin: null, outsideTemperatureF: null, intakeTemperatureF: null,
      panelTemperatureF: null,
      heater: { reachable: false, on: false, runState: 'Stopped', heatLevel: 1, mode: 'Manual', faultCode: null, lastFaultCode: 32, supplyVoltage: 13.6 },
      warmUpPlan: null, hold: null, manualOverride: null, userControl: null, faults: null, fuel: null, batterySoc: null,
      heatModel: null, clockSynchronized: true, lastError: null, lastErrorAt: null, settings: null,
      recentEvents: [],
    };

    const alerts = deriveAlerts(state({ dieselHeater: heater }), allOnline, NOW);

    expect(alerts.map((a) => a.key)).toEqual([
      'heater-override',
      'heater-disabled',
      'heater-rationing',
      'heater-unreachable',
    ]);
  });

  it('warns while the tank heaters are held off, but not while they are held on', () => {
    const tank = (mode: 'on' | 'off') => ({
      tempF: 38.2, temperatureSource: 'outside' as const, temperatureReadAt: null, sensorName: 'Outside', relayOn: false,
      relayChangedAt: null, onHours30d: null, onPercent30d: null, onBelowF: 34, offAboveF: 34.5, recentEvents: [],
      override: { mode, startedAt: '2026-09-16T11:00:00Z', endsAt: '2026-09-16T15:00:00Z' },
    });

    const off = deriveAlerts(state({ tankHeat: tank('off') }), allOnline, NOW);
    const on = deriveAlerts(state({ tankHeat: tank('on') }), allOnline, NOW);

    expect(off.map((a) => [a.key, a.tone, a.area])).toEqual([['tank-override', 'warn', 'freeze']]);
    // 15:00 UTC is 9:00 AM Mountain (MDT): the end time has to be one someone in the RV can read.
    expect(off[0].detail).toContain('until 9:00 AM');
    expect(on).toEqual([]);
  });

  it('warns while User Control holds the heater off, but not while it runs it', () => {
    const heater = (on: boolean) => ({
      asOf: null, enabled: true, away: false, activity: 'User Control', activitySince: null,
      rationing: false, cabin: null, outsideTemperatureF: null, intakeTemperatureF: null,
      panelTemperatureF: null, heater: null, warmUpPlan: null, hold: null, manualOverride: null,
      userControl: { on, heatLevel: on ? 3 : null, startedAt: '2026-09-16T11:00:00Z', endsAt: '2026-09-16T13:00:00Z' },
      faults: null, fuel: null, batterySoc: null, heatModel: null, clockSynchronized: true, lastError: null,
      lastErrorAt: null, settings: null, recentEvents: [],
    });

    const off = deriveAlerts(state({ dieselHeater: heater(false) }), allOnline, NOW);
    const on = deriveAlerts(state({ dieselHeater: heater(true) }), allOnline, NOW);

    expect(off.map((a) => [a.key, a.tone, a.area])).toEqual([['heater-user-off', 'warn', 'heater']]);
    expect(off[0].detail).toBe('User Control until 7:00 AM');
    expect(on).toEqual([]);
  });

  it('puts the held-off warnings ahead of sensor chatter, so a short strip keeps them', () => {
    const alerts = deriveAlerts(
      state({
        temperatures: [
          { id: 't/2', name: 'Diesel Heater Compartment', tempF: 70.3, humidity: 43, pressureHpa: null, sensorBatteryV: 2.48, lowBattery: true, reporting: true, lastReadingAt: null },
        ],
        tankHeat: {
          tempF: 38.2, temperatureSource: 'outside', temperatureReadAt: null, sensorName: 'Outside', relayOn: false,
          relayChangedAt: null, onHours30d: null, onPercent30d: null, onBelowF: 34, offAboveF: 34.5, recentEvents: [],
          override: { mode: 'off', startedAt: '2026-09-16T11:00:00Z', endsAt: '2026-09-16T15:00:00Z' },
        },
      }),
      allOnline,
      NOW,
    );

    expect(alerts.map((a) => a.key)).toEqual(['tank-override', 'sensor-batt-t/2']);
  });

  it('says when the Outside sensor the tank heaters act on has stopped, but only on a live source and never as a wake', () => {
    const tank = (temperatureSource: 'tanks' | 'outside' | null) => ({
      tempF: temperatureSource ? 24.6 : null, temperatureSource, temperatureReadAt: null, sensorName: null,
      relayOn: true, relayChangedAt: null, onHours30d: null, onPercent30d: null, onBelowF: 34, offAboveF: 34.5,
      override: null, recentEvents: [],
    });
    const stale = (key: string): SourceStatus => (key === 'tank' ? 'stale' : 'online');
    const detail = (source: 'tanks' | 'outside' | null) =>
      deriveAlerts(state({ tankHeat: tank(source) }), allOnline, NOW).map((a) => [a.key, a.label, a.detail, a.tone]);

    // Acting on the Outside sensor is how the controller is set up, not a fault.
    expect(detail('outside')).toEqual([]);
    expect(detail('tanks')).toEqual([
      ['tank-sensor', 'Outside sensor not reading', 'tank heaters using the Tanks temperature', 'warn'],
    ]);
    expect(detail(null)).toEqual([['tank-sensor', 'Tank temperature unknown', 'heaters on', 'warn']]);
    // A stale controller's last word on its sensor may be long out of date; its own stale pill says enough.
    expect(deriveAlerts(state({ tankHeat: tank(null) }), stale, NOW).map((a) => a.key)).toEqual(['source-tank']);
  });

  it('says what the relay is doing when a reading was judged stuck, and nothing before the first report', () => {
    const base = {
      tempF: null, temperatureSource: null, temperatureReadAt: null, sensorName: null, relayChangedAt: null,
      onHours30d: null, onPercent30d: null, onBelowF: 34, offAboveF: 34.5, override: null, recentEvents: [],
    };

    // Stuck: the controller may still be acting on it, heaters off.
    const stuck = deriveAlerts(state({ tankHeat: { ...base, relayOn: false } }), allOnline, NOW);
    expect(stuck.map((a) => a.detail)).toEqual(['heaters off']);

    // Settings in, status not yet: nothing is known, so nothing is claimed.
    expect(deriveAlerts(state({ tankHeat: { ...base, relayOn: null } }), allOnline, NOW)).toEqual([]);
  });

  it('puts every alarm ahead of every warning, so a Fault Lockout is never the pill a short strip drops', () => {
    const heater = {
      asOf: null, enabled: true, away: false, activity: 'Fault Lockout', activitySince: null,
      rationing: false, cabin: null, outsideTemperatureF: null, intakeTemperatureF: null,
      panelTemperatureF: null, heater: null, warmUpPlan: null, hold: null, manualOverride: null, userControl: null,
      faults: null, fuel: null, batterySoc: null, heatModel: null, clockSynchronized: true, lastError: null,
      lastErrorAt: null, settings: null, recentEvents: [],
    };
    const statusOf = (key: string): SourceStatus => (key === 'fuel' ? 'stale' : 'online');

    const alerts = deriveAlerts(
      state({
        dieselHeater: heater,
        circulate: {
          tempF: 51, tempReadAt: null, sensorName: 'Outside', activeStage: null, valveOpen: false,
          lastCirculationAt: null, lastCirculationDurationSecs: null, nextCirculationAt: null,
          lastError: 'Temperature unavailable', lastErrorAt: null, startedAt: null, stages: [],
        },
      }),
      statusOf,
      NOW,
    );

    expect(alerts.map((a) => a.key)).toEqual(['heater-lockout', 'source-fuel', 'circ-error']);
  });

  it('drops a circulation error the controller has already moved past', () => {
    // The projection nulls a stale lastError, so anything that reaches here is current.
    const alerts = deriveAlerts(
      state({
        circulate: {
          tempF: 51, tempReadAt: null, sensorName: 'Outside', activeStage: null, valveOpen: false,
          lastCirculationAt: null, lastCirculationDurationSecs: null, nextCirculationAt: null,
          lastError: 'Temperature unavailable', lastErrorAt: null, startedAt: null, stages: [],
        },
      }),
      allOnline,
      NOW,
    );

    expect(alerts).toHaveLength(1);
    expect(alerts[0].area).toBe('freeze');
  });
});

describe('navDots', () => {
  it('shows the strongest tone per area', () => {
    const dots = navDots([
      { key: 'a', label: '', detail: '', tone: 'warn', area: 'power' },
      { key: 'b', label: '', detail: '', tone: 'alarm', area: 'power' },
      { key: 'c', label: '', detail: '', tone: 'stale', area: 'health' },
    ]);

    expect(dots['power']).toBe('alarm');
    expect(dots['health']).toBe('stale');
    expect(dots['temps']).toBeUndefined();
  });
});
