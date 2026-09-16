import { RvState, SourceStatus } from './models';
import { num, relative } from './format';

export type Tone = 'ok' | 'warn' | 'alarm' | 'stale' | 'calm' | 'dim';

export interface Alert {
  key: string;
  label: string;
  detail: string;
  tone: Tone;
  /** Which nav destination this belongs to, so the nav item can carry a dot. */
  area: string;
}

/**
 * Everything that deserves the alert strip, in the design's order: the standing alarms first, then the
 * sources we cannot trust, then the softer warnings. One place derives them so the strip and the nav
 * dots can never disagree.
 */
export function deriveAlerts(
  state: RvState | null,
  statusOf: (key: string) => SourceStatus,
  now: number,
): Alert[] {
  if (!state) {
    return [];
  }

  const alerts: Alert[] = [];
  const push = (key: string, label: string, detail: string, tone: Tone, area: string) =>
    alerts.push({ key, label, detail, tone, area });

  if (state.battery?.starterAlarm) {
    const volts = state.battery.starterVoltage;
    push(
      'starter',
      'Starter battery',
      `${volts === null ? 'no reading' : `${num(volts, 1)} V`} — alarm standing`,
      'alarm',
      'power',
    );
  }

  if (state.fuelPump?.failsafe) {
    push('pump-failsafe', 'Fuel pump fail-safe', 'power-cycle the controller', 'alarm', 'fuel');
  }

  for (const alarm of state.inverter?.alarms ?? []) {
    if (alarm.level !== 'ok') {
      push(
        `inverter-${alarm.key}`,
        `Inverter ${alarm.name.toLowerCase()}`,
        alarm.level === 'alarm' ? 'alarm on the inverter' : 'warning from the inverter',
        alarm.level === 'alarm' ? 'alarm' : 'warn',
        'power',
      );
    }
  }

  if (state.generator?.state === 'Error') {
    push('generator-error', 'Generator', 'reported an error instead of starting', 'alarm', 'generator');
  }

  for (const source of Object.values(state.sources)) {
    const status = statusOf(source.key);
    if (status === 'online') {
      continue;
    }
    push(
      `source-${source.key}`,
      source.name,
      status === 'offline'
        ? source.lastMessageAt
          ? `offline — last heard ${relative(source.lastMessageAt, now)}`
          : 'offline — never connected'
        : `stale — last update ${relative(source.lastMessageAt, now)}`,
      'stale',
      'health',
    );
  }

  for (const sensor of state.temperatures) {
    if (!sensor.reporting) {
      push(`sensor-${sensor.id}`, sensor.name, 'paired, not reporting', 'warn', 'temps');
    } else if (sensor.lowBattery) {
      push(`sensor-batt-${sensor.id}`, sensor.name, 'sensor battery low', 'warn', 'temps');
    }
  }

  if (state.circulate?.lastError) {
    push('circ-error', 'Circulation', state.circulate.lastError, 'warn', 'freeze');
  }

  const heater = state.dieselHeater;
  if (heater) {
    if (heater.activity === 'Manual Override') {
      push('heater-override', 'Manual Override', 'nothing protects the Minimum Temperature', 'warn', 'heater');
    }
    if (heater.activity === 'Fault Lockout') {
      push('heater-lockout', 'Heater Fault Lockout', 'retries used — clear it to restart', 'alarm', 'heater');
    }
    if (!heater.enabled) {
      push('heater-disabled', 'Heater manager disabled', 'Cabin is unprotected', 'warn', 'heater');
    }
    if (heater.rationing) {
      push('heater-rationing', 'Rationing', 'Aux Tank cannot be refilled', 'warn', 'heater');
    }
    if (heater.heater && !heater.heater.reachable) {
      push('heater-unreachable', 'Heater unreachable', 'showing last readings', 'warn', 'heater');
    }
  }

  return alerts;
}

/** The strongest tone per nav area, for the 6px dot on the nav item. */
export function navDots(alerts: Alert[]): Record<string, Tone> {
  const rank: Record<string, number> = { alarm: 3, stale: 2, warn: 1 };
  const dots: Record<string, Tone> = {};
  for (const alert of alerts) {
    const current = dots[alert.area];
    if (!current || (rank[alert.tone] ?? 0) > (rank[current] ?? 0)) {
      dots[alert.area] = alert.tone;
    }
  }
  return dots;
}
