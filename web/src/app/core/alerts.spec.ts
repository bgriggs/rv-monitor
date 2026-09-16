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
      warmUpPlan: null, hold: null, manualOverride: null, faults: null, fuel: null, batterySoc: null,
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
