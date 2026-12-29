import { RvState, SOURCE, SourceStatus, tankNotReading } from './models';
import { atTime, num, relative } from './format';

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
    // The energy monitor has a warning of its own further down.
    if (status === 'online' || source.key === SOURCE.energyMonitor) {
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

  if (state.circulate?.lastError) {
    push('circ-error', 'Circulation', state.circulate.lastError, 'warn', 'freeze');
  }

  // Held off, the tanks lose their thresholds' protection down to the controller's 33 °F floor — someone
  // chose that, but it must not be forgotten. Held on only adds heat, so it stays on its card.
  if (state.tankHeat?.override?.mode === 'off') {
    push(
      'tank-override',
      'Tank heaters held off',
      `until ${atTime(state.tankHeat.override.endsAt)} — thresholds suspended`,
      'warn',
      'freeze',
    );
  }

  // The controller acts on the Outside sensor by design, so that is no news. When it stops the controller copes
  // by itself — the Tanks sensor stands in, and with neither it holds the heat on — so it belongs here rather than
  // waking anyone. Only a live source's account counts: a
  // stale one already has its own pill, and its last word on its sensor may be long out of date.
  const tank = state.tankHeat;
  if (tank && statusOf(SOURCE.tankHeat) === 'online') {
    if (tank.temperatureSource === 'tanks') {
      push('tank-sensor', 'Outside sensor not reading', 'tank heaters using the Tanks temperature', 'warn', 'freeze');
    } else if (tankNotReading(tank)) {
      // Normally the controller holds the heat on with no reading. A reading the server judged stuck is the
      // exception — the controller may still be acting on it — so this says what the relay is actually doing.
      push('tank-sensor', 'Tank temperature unknown', tank.relayOn ? 'heaters on' : 'heaters off', 'warn', 'freeze');
    }
  }

  const heater = state.dieselHeater;
  if (heater) {
    if (heater.activity === 'Manual Override') {
      push('heater-override', 'Manual Override', 'nothing protects the Minimum Temperature', 'warn', 'heater');
    }
    // Warm-up and Hold stand down while the heater is held off, so a cold coach at the wake time has this
    // as its reason. The manager still protects the Minimum Temperature, which is why this is a warning
    // like Manual Override rather than anything louder. Run on, it is doing what was asked and says so on
    // its card.
    if (heater.userControl && !heater.userControl.on) {
      push(
        'heater-user-off',
        'Heater held off',
        `User Control until ${atTime(heater.userControl.endsAt)}`,
        'warn',
        'heater',
      );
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

  // The energy monitor drops off the network and stays off until someone cycles its power, so this says what to
  // do about it. It protects nothing and no figure here comes from it, so unlike the other sources it is a
  // warning, and it comes after the ones about freezing and the heater.
  const energy = state.sources[SOURCE.energyMonitor];
  if (energy && statusOf(SOURCE.energyMonitor) !== 'online') {
    push(
      'energy-offline',
      'Emporia offline',
      energy.lastMessageAt
        ? `may need a power cycle — last heard ${relative(energy.lastMessageAt, now)}`
        : 'may need a power cycle — no answer yet',
      'warn',
      'health',
    );
  }

  // Last of the warnings: a strip too short for everything — the wall panel shows three — should drop a
  // sensor battery before it drops the tank heaters being held off.
  for (const sensor of state.temperatures) {
    if (!sensor.reporting) {
      push(`sensor-${sensor.id}`, sensor.name, 'paired, not reporting', 'warn', 'temps');
    } else if (sensor.lowBattery) {
      push(`sensor-batt-${sensor.id}`, sensor.name, 'sensor battery low', 'warn', 'temps');
    }
  }

  // Alarms, then untrustworthy sources, then warnings, whatever order they were found in: a Fault Lockout
  // raised after a circulation error must not be the one a three-pill strip drops. The sort is stable, so
  // each group keeps the order above.
  const rank: Partial<Record<Tone, number>> = { alarm: 0, stale: 1 };
  return alerts.sort((a, b) => (rank[a.tone] ?? 2) - (rank[b.tone] ?? 2));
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
