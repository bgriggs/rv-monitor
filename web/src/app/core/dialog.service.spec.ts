import { describe, expect, it } from 'vitest';
import { DialogService } from './dialog.service';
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
        validate: (raw) => (raw === '18.4' ? null : 'Enter the depth in centimetres.'),
      },
      run: async () => {
        ran = true;
        return { ok: true };
      },
    });

    dialogs.setInput('60');
    await dialogs.confirm();

    expect(ran).toBe(false);
    expect(dialogs.dialog()?.inputError).toContain('centimetres');

    dialogs.setInput('18.4');
    await dialogs.confirm();

    expect(ran).toBe(true);
  });
});
