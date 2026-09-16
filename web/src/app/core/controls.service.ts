import { Injectable, inject } from '@angular/core';
import { DialogService } from './dialog.service';
import { num } from './format';
import { StateService } from './state.service';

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
}
