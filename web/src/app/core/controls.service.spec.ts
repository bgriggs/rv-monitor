import { provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { ControlsService } from './controls.service';
import { DialogService } from './dialog.service';
import { DieselHeaterState, RvState, TankHeatState } from './models';
import { StateService } from './state.service';

/** 3:10 AM Mountain (MDT), so the presets end at 4:10, 5:10, 7:10 and 11:10. */
const NOW = Date.parse('2026-09-21T09:10:00Z');

const TANK: TankHeatState = {
  tempF: 38.2, temperatureSource: 'outside', temperatureReadAt: null, sensorName: 'Outside', relayOn: false,
  relayChangedAt: null, onHours30d: null, onPercent30d: null,
  onBelowF: 34, offAboveF: 34.5, override: null, recentEvents: [],
};

const HEATER = {
  enabled: true, away: false, activity: 'Minimum', rationing: false, userControl: null,
  cabin: { temperatureF: 58.3, source: 'Ruuvi' },
  settings: { enabled: true, minimumTemperatureF: 45, hysteresisF: 5, faultRetries: 3,
    wakeTarget: { time: '07:30', temperatureF: 67 }, holdLimitMins: 240, warmUpMarginMins: 20 },
} as unknown as DieselHeaterState;

function setup(state: { tankHeat?: TankHeatState; dieselHeater?: DieselHeaterState }) {
  const sent: { path: string; body: unknown }[] = [];
  const fake = {
    state: signal({ tankHeat: TANK, dieselHeater: HEATER, ...state } as unknown as RvState),
    now: signal(NOW),
    send: async (path: string, body?: unknown) => {
      sent.push({ path, body });
      return { ok: true };
    },
  };

  TestBed.resetTestingModule();
  TestBed.configureTestingModule({
    providers: [provideZonelessChangeDetection(), { provide: StateService, useValue: fake }],
  });

  const dialogs = TestBed.inject(DialogService);
  const pick = (label: string) => {
    const option = dialogs.dialog()?.options?.find((o) => o.label === label);
    expect(option, `no option "${label}"`).toBeDefined();
    dialogs.choose(option!);
  };
  const labels = () => dialogs.dialog()?.options?.map((o) => o.label);
  return { controls: TestBed.inject(ControlsService), dialogs, sent, pick, labels };
}

describe('ControlsService — tank heater override', () => {
  it('holds the heaters off for the chosen time, and says so in the alarm tone', async () => {
    const { controls, dialogs, sent, pick, labels } = setup({});

    controls.setTankOverride();
    // Nothing to hand back while the thresholds are in charge.
    expect(labels()).toEqual(['Hold them on', 'Hold them off']);

    pick('Hold them off');
    expect(labels()).toEqual(['1 hour', '2 hours', '4 hours', '8 hours']);
    expect(dialogs.dialog()?.options?.map((o) => o.note)).toEqual([
      'until 4:10 AM', 'until 5:10 AM', 'until 7:10 AM', 'until 11:10 AM',
    ]);

    pick('4 hours');
    expect(dialogs.dialog()?.tone).toBe('alarm');
    expect(dialogs.dialog()?.message).toContain('33 °F');

    await dialogs.confirm();
    expect(sent).toEqual([{ path: '/api/tank-heat/override', body: { mode: 'off', minutes: 240 } }]);
  });

  it('offers the way back to the thresholds while an override stands', async () => {
    const held: TankHeatState = {
      ...TANK,
      override: { mode: 'off', startedAt: '2026-09-21T09:00:00Z', endsAt: '2026-09-21T13:00:00Z' },
    };
    const { controls, dialogs, sent, pick, labels } = setup({ tankHeat: held });

    controls.setTankOverride();
    expect(labels()?.[0]).toBe('Back to the thresholds');
    expect(dialogs.dialog()?.message).toContain('Held off until 7:00 AM');

    pick('Back to the thresholds');
    await dialogs.confirm();

    expect(sent).toEqual([{ path: '/api/tank-heat/override', body: { mode: 'auto' } }]);
  });
});

describe('ControlsService — tank heater override at the freeze floor', () => {
  it('does not offer "off" at or below 33 °F, where the controller refuses it', () => {
    const { controls, dialogs, labels } = setup({ tankHeat: { ...TANK, tempF: 32.8 } });

    controls.setTankOverride();

    expect(labels()).toEqual(['Hold them on']);
    expect(dialogs.dialog()?.message).toContain('The Outside sensor reads 32.8 °F');
  });
});

describe('ControlsService — tank heater override with no reading', () => {
  it('does not offer "off" when the controller has no reading to check its floor by', () => {
    const unread: TankHeatState = { ...TANK, tempF: null, temperatureSource: null, temperatureReadAt: null, relayOn: true };
    const { controls, dialogs, labels } = setup({ tankHeat: unread });

    controls.setTankOverride();

    expect(labels()).toEqual(['Hold them on']);
    expect(dialogs.dialog()?.message).toContain('no current temperature');
  });
});

describe('ControlsService — User Control', () => {
  it('runs the heater at the chosen Heat Level through the manager', async () => {
    const { controls, dialogs, sent, pick, labels } = setup({});

    controls.setHeater();
    expect(labels()).toEqual(['Heat Level 1', 'Heat Level 2', 'Heat Level 3', 'Heat Level 4', 'Off']);

    pick('Heat Level 3');
    pick('2 hours');
    expect(dialogs.dialog()?.cta).toBe('Run at Heat Level 3');
    await dialogs.confirm();

    expect(sent).toEqual([
      {
        path: '/api/diesel-heater/command',
        body: { command: 'setHeater', arguments: { on: true, heatLevel: 3, minutes: 120 } },
      },
    ]);
  });

  it('holds the heater off without a Heat Level, and says the Minimum Temperature still stands', async () => {
    const { controls, dialogs, sent, pick } = setup({});

    controls.setHeater();
    pick('Off');
    pick('8 hours');
    expect(dialogs.dialog()?.message).toContain('Minimum Temperature of 45 °F');
    await dialogs.confirm();

    expect(sent[0].body).toEqual({ command: 'setHeater', arguments: { on: false, minutes: 480 } });
  });

  it('does not offer Off where the manager refuses it: the Cabin at its floor, or not read at all', () => {
    const atFloor = setup({ dieselHeater: { ...HEATER, cabin: { temperatureF: 44.6, source: 'Ruuvi' } } });
    atFloor.controls.setHeater();
    expect(atFloor.labels()).toEqual(['Heat Level 1', 'Heat Level 2', 'Heat Level 3', 'Heat Level 4']);
    expect(atFloor.dialogs.dialog()?.message).toContain('The Cabin is at 44.6 °F');

    const unread = setup({ dieselHeater: { ...HEATER, cabin: { temperatureF: null, source: 'unavailable' } } });
    unread.controls.setHeater();
    expect(unread.labels()).not.toContain('Off');
    expect(unread.dialogs.dialog()?.message).toContain('With no Cabin reading it cannot be held off.');
  });

  it('leaves only Cancel, never a Confirm with nothing behind it, when every choice is ruled out', async () => {
    // Rationing rules out every Heat Level, the Cabin at its floor rules out Off, and there is no User Control
    // to end. This once opened a Confirm whose run threw, and left the kiosk under a spinner for good.
    const heater = { ...HEATER, rationing: true, cabin: { temperatureF: 44.6, source: 'Ruuvi' } } as DieselHeaterState;
    const { controls, dialogs, sent, labels } = setup({ dieselHeater: heater });

    controls.setHeater();

    expect(labels()).toEqual([]);
    expect(dialogs.dialog()?.phase).toBe('options');
    expect(dialogs.dialog()?.message).toContain('Rationing');
    expect(dialogs.dialog()?.message).toContain('cannot be held off');
    await dialogs.confirm();
    expect(sent).toEqual([]);
    expect(dialogs.dialog()?.phase).toBe('options');
  });

  it('says that taking User Control ends a Manual Override, which the manager accepts', () => {
    const { controls, dialogs, labels } = setup({ dieselHeater: { ...HEATER, activity: 'Manual Override' } });

    controls.setHeater();

    expect(dialogs.dialog()?.message).toMatch(/^This ends the Manual Override\./);
    expect(labels()).toContain('Heat Level 1');
  });

  it('offers only Off while Rationing, and the way out while in User Control', async () => {
    const heater = {
      ...HEATER,
      activity: 'User Control',
      rationing: true,
      userControl: { on: false, heatLevel: null, startedAt: '2026-09-21T09:00:00Z', endsAt: '2026-09-21T11:00:00Z' },
    } as DieselHeaterState;
    const { controls, dialogs, sent, pick, labels } = setup({ dieselHeater: heater });

    controls.setHeater();
    // The manager refuses to run the heater through Rationing, so no Heat Level is offered then.
    expect(labels()).toEqual(['End User Control', 'Off']);
    expect(dialogs.dialog()?.message).toContain('Held off until 5:00 AM');

    pick('End User Control');
    await dialogs.confirm();

    expect(sent[0].body).toEqual({ command: 'releaseUserControl', arguments: null });
  });
});

describe('ControlsService — Wake Target time', () => {
  it('opens a time picker on the current setting rather than a list of presets', () => {
    const { controls, dialogs } = setup({});

    controls.editWakeTime();

    const dialog = dialogs.dialog()!;
    expect(dialog.options).toBeUndefined();
    expect(dialog.input?.type).toBe('time');
    // Opening on 07:30 means a small change is a small adjustment, not starting from blank.
    expect(dialog.inputValue).toBe('07:30');
  });

  it('accepts a time earlier than the old list ever offered', async () => {
    const { controls, dialogs, sent } = setup({});

    controls.editWakeTime();
    dialogs.setInput('05:15');
    await dialogs.confirm();

    expect(sent).toEqual([{
      path: '/api/diesel-heater/config',
      body: { wakeTarget: { time: '05:15', temperatureF: 67 } },
    }]);
  });

  it('sends HH:mm even when the browser reports seconds', async () => {
    const { controls, dialogs, sent } = setup({});

    controls.editWakeTime();
    dialogs.setInput('04:45:00');
    await dialogs.confirm();

    expect(sent[0].body).toEqual({ wakeTarget: { time: '04:45', temperatureF: 67 } });
  });

  it('refuses a cleared field instead of sending it', async () => {
    const { controls, dialogs, sent } = setup({});

    controls.editWakeTime();
    dialogs.setInput('');
    await dialogs.confirm();

    expect(sent).toEqual([]);
    expect(dialogs.dialog()?.inputError).toBe('Choose a time.');
  });
});
