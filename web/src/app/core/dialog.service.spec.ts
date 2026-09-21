import { afterEach, describe, expect, it, vi } from 'vitest';
import { DialogService, PENDING_LIMIT_MS } from './dialog.service';
import { CommandOutcome } from './state.service';

function open(dialogs: DialogService, outcome: CommandOutcome | Promise<CommandOutcome>) {
  dialogs.open({
    title: 'Run the transfer pump?',
    message: 'It stops automatically after 2 min 30 s.',
    cta: 'Pump ON',
    tone: 'ok',
    pendingLabel: 'Starting the pump…',
    run: async () => outcome,
  });
}

describe('DialogService', () => {
  it('closes with a toast when the device confirms', async () => {
    const dialogs = new DialogService();
    open(dialogs, { ok: true, message: 'Pump on' });

    await dialogs.confirm();

    expect(dialogs.dialog()).toBeNull();
    expect(dialogs.toast()).toBe('Pump on');
  });

  it('shows a rejection as failed', async () => {
    const dialogs = new DialogService();
    open(dialogs, { ok: false, message: 'The fail-safe is tripped.' });

    await dialogs.confirm();

    expect(dialogs.dialog()?.phase).toBe('failed');
    expect(dialogs.dialog()?.failure).toContain('fail-safe');
  });

  it('keeps "we could not tell" apart from "it was refused"', async () => {
    const dialogs = new DialogService();
    open(dialogs, { ok: false, unknown: true, message: 'The pump did not report the change.' });

    await dialogs.confirm();

    // Saying "Not applied" for a pump that is in fact running sends someone to press the button again.
    expect(dialogs.dialog()?.phase).toBe('unknown');
  });

  it('does not apply a late outcome to a dialog opened after it', async () => {
    const dialogs = new DialogService();
    let release: (outcome: CommandOutcome) => void = () => {};
    const slow = new Promise<CommandOutcome>((resolve) => (release = resolve));
    open(dialogs, slow);

    const pending = dialogs.confirm();
    dialogs.close();
    open(dialogs, { ok: true, message: 'Pump off' });
    const second = dialogs.dialog();

    release({ ok: false, message: 'The first command was refused.' });
    await pending;

    // The second dialog is still waiting for its own confirmation, untouched.
    expect(dialogs.dialog()?.id).toBe(second?.id);
    expect(dialogs.dialog()?.phase).toBe('confirm');
  });

  it('leads from a first choice to a second, and sends only the one finally chosen', async () => {
    const dialogs = new DialogService();
    let sent: unknown;
    dialogs.open({
      title: 'Run the heater',
      message: 'Pick a Heat Level.',
      cta: 'Confirm',
      tone: 'ok',
      pendingLabel: 'Sending…',
      options: [
        {
          label: 'Off',
          then: {
            message: 'Hold the heater off for how long?',
            options: [
              {
                label: '2 hours',
                value: { on: false, minutes: 120 },
                confirm: { message: 'Held off until 5:10 AM.', cta: 'Hold heater off', tone: 'alarm' },
              },
            ],
          },
        },
      ],
      run: async ({ option }) => {
        sent = option?.value;
        return { ok: true };
      },
    });

    dialogs.choose(dialogs.dialog()!.options![0]);

    // Still choosing: nothing may be sent from the first list.
    expect(dialogs.dialog()?.phase).toBe('options');
    expect(dialogs.dialog()?.message).toBe('Hold the heater off for how long?');
    expect(dialogs.dialog()?.options?.map((o) => o.label)).toEqual(['2 hours']);

    dialogs.choose(dialogs.dialog()!.options![0]);

    // The confirm step says exactly what this choice does, in its own tone.
    expect(dialogs.dialog()?.phase).toBe('confirm');
    expect(dialogs.dialog()?.message).toBe('Held off until 5:10 AM.');
    expect(dialogs.dialog()?.cta).toBe('Hold heater off');
    expect(dialogs.dialog()?.tone).toBe('alarm');
    expect(dialogs.dialog()?.pendingLabel).toBe('Sending…');

    await dialogs.confirm();

    expect(sent).toEqual({ on: false, minutes: 120 });
  });

  describe('never leaves a locked kiosk covered by a pending dialog', () => {
    afterEach(() => vi.useRealTimers());

    it('stays at the choosing step, with only Cancel, when every choice has been ruled out', async () => {
      const dialogs = new DialogService();
      let ran = false;
      dialogs.open({
        title: 'Run the heater',
        message: 'Rationing, and the Cabin is at its Minimum Temperature.',
        cta: 'Confirm',
        tone: 'ok',
        pendingLabel: 'Sending…',
        options: [],
        run: async () => {
          ran = true;
          return { ok: true };
        },
      });

      // No Confirm step to reach, and pressing it anyway does nothing.
      expect(dialogs.dialog()?.phase).toBe('options');
      await dialogs.confirm();
      expect(ran).toBe(false);
      expect(dialogs.dialog()?.phase).toBe('options');
    });

    it('settles a run that throws as failed, with a way out', async () => {
      const dialogs = new DialogService();
      dialogs.open({
        title: 'Run the heater',
        message: '',
        cta: 'Confirm',
        tone: 'ok',
        pendingLabel: 'Sending…',
        run: async () => {
          throw new TypeError("Cannot destructure property 'command' of undefined");
        },
      });

      await dialogs.confirm();

      // Failed, which has a Close button; the throw happened before anything could be sent.
      expect(dialogs.dialog()?.phase).toBe('failed');
      expect(dialogs.dialog()?.failure).toContain('nothing was sent');
    });

    it('gives up waiting on a run that never settles, as unknown rather than failed', async () => {
      vi.useFakeTimers();
      const dialogs = new DialogService();
      let answer: (outcome: CommandOutcome) => void = () => {};
      open(dialogs, new Promise<CommandOutcome>((resolve) => (answer = resolve)));

      void dialogs.confirm();
      await vi.advanceTimersByTimeAsync(PENDING_LIMIT_MS - 1);
      expect(dialogs.dialog()?.phase).toBe('pending');

      await vi.advanceTimersByTimeAsync(1);
      // Unknown has a Close button, and says to check: the command may well have gone through.
      expect(dialogs.dialog()?.phase).toBe('unknown');
      expect(dialogs.dialog()?.failure).toContain('check before trying again');

      // A late answer is still the answer, while "no answer" is on screen.
      answer({ ok: false, message: 'The fail-safe is tripped.' });
      await vi.advanceTimersByTimeAsync(0);
      expect(dialogs.dialog()?.phase).toBe('failed');
      expect(dialogs.dialog()?.failure).toContain('fail-safe');
    });
  });

  it('refuses to send while a value fails its own validation', async () => {
    const dialogs = new DialogService();
    let ran = false;
    dialogs.open({
      title: 'Record a fuel measurement',
      message: '',
      cta: 'Record measurement',
      tone: 'ok',
      pendingLabel: 'Recording…',
      input: {
        label: 'Fuel Depth',
        unit: 'cm',
        validate: (raw) => (raw === '18.4' ? null : 'Enter the depth in centimeters.'),
      },
      run: async () => {
        ran = true;
        return { ok: true };
      },
    });

    dialogs.setInput('60');
    await dialogs.confirm();

    expect(ran).toBe(false);
    expect(dialogs.dialog()?.inputError).toContain('centimeters');

    dialogs.setInput('18.4');
    await dialogs.confirm();

    expect(ran).toBe(true);
  });
});
