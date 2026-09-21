import { Injectable, inject } from '@angular/core';
import { DialogOption, DialogService } from './dialog.service';
import { atTime, num } from './format';
import { tankNotReading } from './models';
import { CommandOutcome, StateService } from './state.service';

/**
 * How long a user control can be asked to last. Every one of them ends by itself, so these run from "an
 * hour's grace" to "the rest of the night" — nothing is ever held indefinitely from a wall.
 */
export const CONTROL_MINUTES = [60, 120, 240, 480];

/** The tank controller's freeze floor: a constant there, not a setting, and the one thing "off" cannot override. */
const TANK_FREEZE_FLOOR_F = 33;

const NOTHING_CHOSEN: CommandOutcome = { ok: false, message: 'Nothing was chosen, so nothing was sent.' };

const END_USER_CONTROL =
  'The manager goes back to normal control now — the Minimum Temperature, and any Warm-up or Hold that is due.';

/**
 * The control flows that appear on more than one screen, so the Overview and the detail screens cannot
 * drift apart in what they warn about before moving something physical.
 */
@Injectable({ providedIn: 'root' })
export class ControlsService {
  private readonly state = inject(StateService);
  private readonly dialogs = inject(DialogService);

  startGenerator(): void {
    this.dialogs.open({
      title: 'Start the generator?',
      message: 'The Victron system will crank the generator and bring it online.',
      cta: 'Start generator',
      tone: 'ok',
      pendingLabel: 'Starting — waiting for the generator to come up…',
      options: [
        { label: 'Until stopped', note: 'runs until you stop it', value: null },
        { label: '30 minutes', value: 30 },
        { label: '1 hour', value: 60 },
        { label: '2 hours', value: 120 },
      ],
      run: async ({ option }) =>
        this.state.send('/api/generator/start', { durationMinutes: (option?.value ?? null) as number | null }),
    });
  }

  stopGenerator(): void {
    const generator = this.state.state()?.generator;
    this.dialogs.open({
      title: 'Stop the generator?',
      message: generator?.startedByAutoStart
        ? 'This run was started by an auto-start condition. Stopping may not hold: while the battery is '
          + `below ${num(generator.autoStopSoc, 0)} % the system can start it again.`
        : 'The generator will cool down and then stop.',
      cta: 'Stop generator',
      tone: 'alarm',
      pendingLabel: 'Stopping — waiting for the generator to wind down…',
      run: async () => this.state.send('/api/generator/stop'),
    });
  }

  toggleAway(): void {
    const away = this.state.state()?.dieselHeater?.away ?? false;
    this.dialogs.open({
      title: away ? 'Turn Away off?' : 'Turn Away on?',
      message: away
        ? 'Warm-up and Hold come back, starting with the next Wake Target.'
        : 'Only the Minimum Temperature is kept. This ends any Warm-up or Hold now in progress.',
      cta: away ? 'Turn Away off' : 'Turn Away on',
      tone: away ? 'ok' : 'alarm',
      pendingLabel: 'Updating…',
      run: async () =>
        this.state.send('/api/diesel-heater/command', { command: 'setAway', arguments: { away: !away } }),
    });
  }

  /** The Wake Target time, which the Overview offers as a tap-to-edit field. */
  editWakeTime(): void {
    const settings = this.state.state()?.dieselHeater?.settings;
    if (!settings) {
      return;
    }

    this.dialogs.open({
      title: 'Set the Wake Target time',
      message:
        `The heater aims to have the Cabin at ${num(settings.wakeTarget.temperatureF, 0)} °F by this time, `
        + `starting as late as the Heat Model allows. Mountain Time, 24-hour.`,
      cta: 'Save Wake Target',
      tone: 'ok',
      pendingLabel: 'Sending to the heater manager…',
      input: {
        label: 'Wake Target time',
        unit: '',
        placeholder: settings.wakeTarget.time,
        validate: (raw) =>
          /^([01]\d|2[0-3]):[0-5]\d$/.test(raw.trim())
            ? null
            : 'Use a 24-hour Mountain time like 07:30.',
      },
      run: async ({ input }) =>
        this.state.send('/api/diesel-heater/config', {
          wakeTarget: { time: input!.trim(), temperatureF: settings.wakeTarget.temperatureF },
        }),
    });
  }

  /**
   * The fuel pump trio. These live here rather than on the Heater fuel screen because the wall panel
   * offers them too, and a manual run that warns about the fail-safe on one screen but not the other is
   * how someone ends up latching it.
   */
  pumpOn(): void {
    this.dialogs.open({
      title: 'Run the transfer pump?',
      message:
        `This fills the Aux Tank from the main tank and puts the controller in Manual. It stops `
        + `automatically after ${this.pumpLimitText()} — the controller latches a fail-safe at four minutes, `
        + `and clearing that needs a physical power cycle in the RV.`,
      cta: 'Pump ON',
      tone: 'ok',
      pendingLabel: 'Starting the pump…',
      run: async () => this.state.send('/api/fuel-pump/on'),
    });
  }

  pumpOff(): void {
    this.dialogs.open({
      title: 'Stop the pump?',
      message: 'The pump stops and the controller stays in Manual until you return it to Auto.',
      cta: 'Pump OFF',
      tone: 'alarm',
      pendingLabel: 'Stopping the pump…',
      run: async () => this.state.send('/api/fuel-pump/off'),
    });
  }

  pumpAuto(): void {
    const level = this.state.state()?.fuelPump?.levelPct;
    this.dialogs.open({
      title: 'Return the pump to Auto?',
      message:
        level !== null && level !== undefined && level < 30
          ? `The controller takes over again. The tank is at ${num(level, 1)} %, below the 30 % refill `
            + 'point, so it will start a fill straight away.'
          : 'The controller takes over again and refills the tank by itself below 30 %.',
      cta: 'Return to Auto',
      tone: 'ok',
      pendingLabel: 'Handing the pump back…',
      run: async () => this.state.send('/api/fuel-pump/auto'),
    });
  }

  /**
   * The three heater-manager recoveries. The panel surfaces these because they are exactly what a
   * standing alarm asks someone to do, and it is the screen they will be standing in front of.
   */
  releaseOverride(): void {
    this.dialogs.open({
      title: 'Release the Manual Override?',
      message: 'The service takes the heater over as it finds it and Minimum Temperature protection resumes immediately.',
      cta: 'Release',
      tone: 'ok',
      pendingLabel: 'Releasing — up to 35 s…',
      run: async () => this.heaterCommand('releaseOverride'),
    });
  }

  clearLockout(): void {
    const retries = this.state.state()?.dieselHeater?.settings?.faultRetries ?? 3;
    this.dialogs.open({
      title: 'Clear the Fault Lockout?',
      message: `Check the heater first: it stopped itself after ${retries} Fault Retries, and clearing lets the service try to start it again.`,
      cta: 'Clear lockout',
      tone: 'alarm',
      pendingLabel: 'Clearing — up to 35 s…',
      run: async () => this.heaterCommand('clearFaultLockout'),
    });
  }

  endHold(): void {
    this.dialogs.open({
      title: 'End the Hold?',
      message: 'The heater stops holding the target. Minimum Temperature protection carries on.',
      cta: 'End Hold',
      tone: 'alarm',
      pendingLabel: 'Ending the Hold…',
      run: async () => this.heaterCommand('endHold'),
    });
  }

  /**
   * The Cabin floor the manager holds, day and night. This is the panel's thermostat: raising it is how
   * you ask for heat, and it is the only safe way to do so. Commanding the heater directly would land as
   * a Manual Override and stand the manager down until midnight, taking freeze protection with it.
   *
   * Offered as a few presets rather than a text field because this is tapped on a wall in the dark.
   */
  setMinimumTemperature(): void {
    const settings = this.state.state()?.dieselHeater?.settings;
    if (!settings) {
      return;
    }

    this.dialogs.open({
      title: 'Set the Minimum Temperature',
      message:
        `The manager runs the heater to keep the Cabin at or above this, day and night. It is `
        + `${num(settings.minimumTemperatureF, 0)} °F now.`,
      cta: 'Save Minimum Temperature',
      tone: 'ok',
      pendingLabel: 'Sending to the heater manager…',
      options: [
        { label: '40 °F', note: 'pipes only', value: 40 },
        { label: '45 °F', note: 'the usual floor', value: 45 },
        { label: '50 °F', note: 'warmer', value: 50 },
        { label: '55 °F', note: 'comfortable', value: 55 },
      ],
      run: async ({ option }) =>
        this.state.send('/api/diesel-heater/config', { minimumTemperatureF: option?.value as number }),
    });
  }

  /** The temperature the Warm-up aims to have the Cabin at by the Wake Target time. */
  setWakeTemperature(): void {
    const settings = this.state.state()?.dieselHeater?.settings;
    if (!settings) {
      return;
    }

    this.dialogs.open({
      title: 'Set the Wake Target temperature',
      message:
        `The heater aims to have the Cabin this warm by ${settings.wakeTarget.time}, starting as late as `
        + `the Heat Model allows.`,
      cta: 'Save Wake Target',
      tone: 'ok',
      pendingLabel: 'Sending to the heater manager…',
      options: [62, 65, 68, 70].map((value) => ({ label: `${value} °F`, value })),
      run: async ({ option }) =>
        this.state.send('/api/diesel-heater/config', {
          wakeTarget: { time: settings.wakeTarget.time, temperatureF: option?.value as number },
        }),
    });
  }

  /** The Wake Target time as presets, for the panel; the desktop screens keep the free-text editor. */
  setWakeTime(): void {
    const settings = this.state.state()?.dieselHeater?.settings;
    if (!settings) {
      return;
    }

    this.dialogs.open({
      title: 'Set the Wake Target time',
      message:
        `The heater aims to have the Cabin at ${num(settings.wakeTarget.temperatureF, 0)} °F by this time. `
        + `Mountain Time.`,
      cta: 'Save Wake Target',
      tone: 'ok',
      pendingLabel: 'Sending to the heater manager…',
      options: ['06:00', '06:30', '07:00', '07:30'].map((value) => ({ label: value, value })),
      run: async ({ option }) =>
        this.state.send('/api/diesel-heater/config', {
          wakeTarget: { time: option?.value as string, temperatureF: settings.wakeTarget.temperatureF },
        }),
    });
  }

  /**
   * The tank heater override: held on or held off for a while, whatever the thresholds say, or handed back
   * to them. The controller owns it — including the 33 °F floor at which "off" gives way — so every
   * override ends by itself and nothing here has to remember to undo one.
   */
  setTankOverride(): void {
    const tank = this.state.state()?.tankHeat;
    const held = tank?.override ?? null;
    const thresholds =
      tank?.onBelowF === null || tank?.onBelowF === undefined
        ? 'its thresholds'
        : `its thresholds, on at or below ${num(tank.onBelowF, 1)} °F and off above ${num(tank.offAboveF, 1)} °F`;

    const options: DialogOption[] = [];
    if (held) {
      options.push({
        label: 'Back to the thresholds',
        note: 'end the override now',
        value: { mode: 'auto' },
        confirm: {
          message: `The controller goes back to ${thresholds}, straight away.`,
          cta: 'End override',
          tone: 'ok',
          pendingLabel: 'Handing the tank heaters back…',
        },
      });
    }

    options.push(
      {
        label: 'Hold them on',
        note: 'whatever the thresholds say',
        then: {
          message: 'Hold the tank heaters on for how long?',
          options: this.durations(
            (until) => ({
              message: `The tank heaters stay on until about ${until}, whatever the thresholds say, and then go back to them.`,
              cta: 'Hold heaters on',
              tone: 'ok',
              pendingLabel: 'Holding the tank heaters on…',
            }),
            (minutes) => ({ mode: 'on', minutes }),
          ),
        },
      },
    );

    // The controller refuses "off" at or below its 33 °F freeze floor, and with no current reading to check
    // the floor by — which the status now says outright. Offering it then would only be a refusal waiting to
    // happen.
    const atFloor = tank?.tempF !== null && tank?.tempF !== undefined && tank.tempF <= TANK_FREEZE_FLOOR_F;
    const unread = tankNotReading(tank);
    if (!atFloor && !unread) {
      options.push({
        label: 'Hold them off',
        note: `unless the tanks reach ${TANK_FREEZE_FLOOR_F} °F`,
        then: {
          message: 'Hold the tank heaters off for how long?',
          options: this.durations(
            (until) => ({
              message:
                `The tank heaters stay off until about ${until}, whatever the thresholds say. If the tanks fall `
                + `to ${TANK_FREEZE_FLOOR_F} °F the override ends there and the thresholds take over again.`,
              cta: 'Hold heaters off',
              tone: 'alarm',
              pendingLabel: 'Holding the tank heaters off…',
            }),
            (minutes) => ({ mode: 'off', minutes }),
          ),
        },
      });
    }

    this.dialogs.open({
      title: 'Override the tank heaters',
      message: [
        held
          ? `Held ${held.mode} until ${atTime(held.endsAt)}. Choose again to change it, or hand them back to the thresholds.`
          : 'Hold the tank heaters on or off for a while, whatever the thresholds say. Every override ends by itself.',
        unread
          ? 'With no tank temperature to check the freeze floor by, they cannot be held off.'
          : atFloor
            ? `The tanks are at ${num(tank?.tempF, 1)} °F, at or below the ${TANK_FREEZE_FLOOR_F} °F freeze floor, so they cannot be held off.`
            : '',
      ].filter(Boolean).join(' '),
      cta: 'Confirm',
      tone: 'ok',
      pendingLabel: 'Sending to the tank heater controller…',
      options,
      run: async ({ option }) =>
        option?.value ? this.state.send('/api/tank-heat/override', option.value) : NOTHING_CHOSEN,
    });
  }

  /**
   * User Control: the manager runs the heater on at a Heat Level, or holds it off, until the time is up.
   * This is how the heater is worked from here. Commanding it directly would land as a Manual Override and
   * stand the manager down until midnight; asking the manager keeps the Minimum Temperature protected the
   * whole time, even with the heater held off.
   */
  setHeater(): void {
    const heater = this.state.state()?.dieselHeater;
    if (!heater) {
      return;
    }

    const control = heater.userControl;
    const minimum = heater.settings ? `${num(heater.settings.minimumTemperatureF, 0)} °F` : 'its floor';
    const options: DialogOption[] = [];

    if (control) {
      options.push({
        label: 'End User Control',
        note: 'back to normal control',
        value: { command: 'releaseUserControl' },
        confirm: {
          message: END_USER_CONTROL,
          cta: 'End User Control',
          tone: 'ok',
          pendingLabel: 'Handing the heater back — up to 40 s…',
        },
      });
    }

    // Rationing is the Aux Tank that cannot be refilled, and the manager refuses to run the heater through
    // it. Offering a Heat Level then would only be a refusal waiting to happen.
    if (!heater.rationing) {
      for (const level of [1, 2, 3, 4]) {
        options.push({
          label: `Heat Level ${level}`,
          note: level === 1 ? 'gentlest' : level === 4 ? 'full heat' : undefined,
          then: {
            message: `Run the heater at Heat Level ${level} for how long?`,
            options: this.durations(
              (until) => ({
                message:
                  `The manager runs the heater at Heat Level ${level} until about ${until}, then goes back to normal `
                  + 'control. Warm-up and Hold stand down meanwhile.',
                cta: `Run at Heat Level ${level}`,
                tone: 'ok',
                pendingLabel: 'Starting the heater — up to 40 s…',
              }),
              (minutes) => ({ command: 'setHeater', arguments: { on: true, heatLevel: level, minutes } }),
            ),
          },
        });
      }
    }

    // The manager refuses to hold the heater off with the Cabin already at or below its Minimum Temperature, or
    // with no Cabin reading to watch it by — the same reasoning as the tank dialog's "off" at its floor.
    const cabin = heater.cabin?.temperatureF ?? null;
    const floor = heater.settings?.minimumTemperatureF ?? null;
    const offRefused = cabin === null || (floor !== null && cabin <= floor);
    if (!offRefused) {
      options.push({
        label: 'Off',
        note: `Minimum ${minimum} still kept`,
        then: {
          message: 'Hold the heater off for how long?',
          options: this.durations(
            (until) => ({
              message:
                `The manager keeps the heater off until about ${until}. If the Cabin falls to the Minimum `
                + `Temperature of ${minimum}, it ends this and heats to protect it.`,
              cta: 'Hold heater off',
              tone: 'alarm',
              pendingLabel: 'Stopping the heater — up to 40 s…',
            }),
            (minutes) => ({ command: 'setHeater', arguments: { on: false, minutes } }),
          ),
        },
      });
    }

    this.dialogs.open({
      title: 'Run the heater',
      message: [
        control
          ? `${control.on ? `On at Heat Level ${control.heatLevel ?? '—'}` : 'Held off'} until ${atTime(control.endsAt)}. `
            + 'Choose again to change it, or end User Control.'
          : heater.rationing
            ? 'Rationing — the Aux Tank cannot be refilled, so the heater cannot be run.'
            // The manager accepts this during a Manual Override and takes the heater back, which is worth
            // saying: it is also the way to end one from here with a choice of what happens next.
            : `${heater.activity === 'Manual Override' ? 'This ends the Manual Override. ' : ''}The manager runs `
              + `the heater your way until the time is up, and keeps protecting the Minimum Temperature of `
              + `${minimum} throughout.`,
        !offRefused
          ? ''
          : cabin === null
            ? 'With no Cabin reading it cannot be held off.'
            : `The Cabin is at ${num(cabin, 1)} °F, at or below its Minimum Temperature, so it cannot be held off.`,
      ].filter(Boolean).join(' '),
      cta: 'Confirm',
      tone: 'ok',
      pendingLabel: 'Sending to the heater manager — up to 40 s…',
      options,
      run: async ({ option }) => {
        // With every choice ruled out the dialog never reaches Confirm, but a guard costs nothing.
        const value = option?.value as { command: string; arguments?: Record<string, unknown> } | undefined;
        return value ? this.heaterCommand(value.command, value.arguments) : NOTHING_CHOSEN;
      },
    });
  }

  releaseUserControl(): void {
    this.dialogs.open({
      title: 'End User Control?',
      message: END_USER_CONTROL,
      cta: 'End User Control',
      tone: 'ok',
      pendingLabel: 'Handing the heater back — up to 40 s…',
      run: async () => this.heaterCommand('releaseUserControl'),
    });
  }

  /** How long a manual pump run is allowed to last, in words. Shared so the screens cannot disagree. */
  pumpLimitText(): string {
    const limit = this.state.state()?.fuelPump?.manualRunLimitSecs;
    return limit === null || limit === undefined ? 'its' : `${Math.floor(limit / 60)} min ${limit % 60} s`;
  }

  private heaterCommand(command: string, args?: Record<string, unknown>) {
    return this.state.send('/api/diesel-heater/command', { command, arguments: args ?? null });
  }

  /** The duration presets, each saying when it would end so nobody has to do the sum at 2 am. */
  private durations(
    confirm: (until: string) => DialogOption['confirm'],
    value: (minutes: number) => unknown,
  ): DialogOption[] {
    const now = this.state.now();
    return CONTROL_MINUTES.map((minutes) => {
      const until = atTime(new Date(now + minutes * 60_000).toISOString());
      return {
        label: minutes === 60 ? '1 hour' : `${minutes / 60} hours`,
        note: `until ${until}`,
        value: value(minutes),
        confirm: confirm(until),
      };
    });
  }
}
