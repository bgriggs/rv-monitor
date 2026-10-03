import { Injectable, signal } from '@angular/core';
import { CommandOutcome } from './state.service';

export type DialogPhase = 'options' | 'confirm' | 'pending' | 'failed' | 'unknown';

export interface DialogOption {
  label: string;
  note?: string;
  /** Passed back to run() when this option is chosen. */
  value?: unknown;
  /**
   * A second choice this one leads to, as a heater run's duration follows its Heat Level. Choosing it
   * shows these options in place of the first, so one dialog carries both without a row of buttons.
   */
  then?: { message: string; options: DialogOption[] };
  /**
   * How the confirm step reads once this is chosen, where it differs from the dialog's own — so "hold the
   * tank heaters off" can say exactly what it will do, in the alarm tone, while "on" stays calm.
   */
  confirm?: Partial<Pick<DialogRequest, 'message' | 'cta' | 'tone' | 'pendingLabel'>>;
}

export interface DialogRequest {
  title: string;
  message: string;
  cta: string;
  tone: 'ok' | 'alarm';
  pendingLabel: string;
  /** Offered first, as the generator's duration choice is. */
  options?: DialogOption[];
  /**
   * A single value to collect, as the Fuel Depth measurement does. `type: 'time'` asks for the browser's
   * own time control — on the wall tablet, Android's time picker, so any time is a tap away without
   * summoning a keyboard. `value` pre-fills it, so the picker opens on the setting being changed.
   */
  input?: {
    label: string;
    unit: string;
    placeholder?: string;
    type?: 'text' | 'time';
    value?: string;
    validate: (raw: string) => string | null;
  };
  run: (choice: { option?: DialogOption; input?: string }) => Promise<CommandOutcome>;
}

/**
 * How long a dialog may sit at pending before it stops holding the screen. Comfortably above the longest
 * legitimate wait — User Control, 35 s for the manager plus the status re-read — because on the wall panel a
 * pending dialog has no buttons, and the tablet is a locked kiosk nobody can reload by hand.
 */
export const PENDING_LIMIT_MS = 60_000;

const STILL_WAITING =
  'No answer after a minute. The command may have gone through, so check before trying again.';

const RUN_FAILED = 'The dashboard hit an error before sending that, so nothing was sent.';

interface OpenDialog extends DialogRequest {
  /** Identifies this dialog, so a late outcome cannot be applied to whatever was opened after it. */
  id: number;
  phase: DialogPhase;
  chosen?: DialogOption;
  inputValue: string;
  inputError: string | null;
  failure: string | null;
}

/**
 * The confirmation flow every physical action goes through. Nothing is sent until the CTA is pressed,
 * and the dialog stays open showing pending until the device has answered — never closing optimistically.
 */
@Injectable({ providedIn: 'root' })
export class DialogService {
  private readonly _dialog = signal<OpenDialog | null>(null);
  private readonly _toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;
  private nextId = 1;

  readonly dialog = this._dialog.asReadonly();
  readonly toast = this._toast.asReadonly();

  open(request: DialogRequest): void {
    this._dialog.set({
      ...request,
      id: this.nextId++,
      // A list of choices that turns out empty stays at the choosing step, where Cancel is the only way on,
      // rather than skipping to a Confirm with nothing to send.
      phase: request.options ? 'options' : 'confirm',
      inputValue: request.input?.value ?? '',
      inputError: null,
      failure: null,
    });
  }

  choose(option: DialogOption): void {
    const dialog = this._dialog();
    if (!dialog) {
      return;
    }
    if (option.then) {
      this._dialog.set({ ...dialog, message: option.then.message, options: option.then.options });
      return;
    }
    this._dialog.set({ ...dialog, ...option.confirm, chosen: option, phase: 'confirm' });
  }

  setInput(value: string): void {
    const dialog = this._dialog();
    if (!dialog) {
      return;
    }
    this._dialog.set({ ...dialog, inputValue: value, inputError: null });
  }

  close(): void {
    this._dialog.set(null);
  }

  async confirm(): Promise<void> {
    const dialog = this._dialog();
    // Only from the confirm step: never while still choosing, never twice, never again once answered.
    if (!dialog || dialog.phase !== 'confirm') {
      return;
    }

    if (dialog.input) {
      const error = dialog.input.validate(dialog.inputValue);
      if (error) {
        this._dialog.set({ ...dialog, inputError: error });
        return;
      }
    }

    this._dialog.set({ ...dialog, phase: 'pending' });

    // Pending has no buttons, so nothing may leave a dialog there for good: not a run() that throws, and
    // not one that never settles. Either would cover a locked kiosk until someone power-cycled it.
    const running = this.settle(dialog);
    let timer: ReturnType<typeof setTimeout> | undefined;
    const gaveUp = new Promise<null>((resolve) => (timer = setTimeout(() => resolve(null), PENDING_LIMIT_MS)));
    const first = await Promise.race([running, gaveUp]);
    clearTimeout(timer);

    if (first) {
      this.apply(dialog, first, 'pending');
      return;
    }

    if (this._dialog()?.id === dialog.id) {
      this._dialog.set({ ...dialog, phase: 'unknown', failure: STILL_WAITING });
    }

    // Still listening: a late answer is the real one, and replaces "no answer" if that is still showing.
    this.apply(dialog, await running, 'unknown');
  }

  /** Runs the command, turning a throw into a failure: it happened before anything was sent. */
  private async settle(dialog: OpenDialog): Promise<CommandOutcome> {
    try {
      return await dialog.run({ option: dialog.chosen, input: dialog.inputValue });
    } catch {
      return { ok: false, message: RUN_FAILED };
    }
  }

  /**
   * Shows an outcome on the dialog that asked for it, if that is still on screen in the phase it was left in.
   * @param expected The phase this dialog was left in while the outcome was awaited.
   */
  private apply(dialog: OpenDialog, outcome: CommandOutcome, expected: DialogPhase): void {
    // The dialog may have been closed, or replaced by another, while the device was thinking.
    const current = this._dialog();
    if (current?.id !== dialog.id || current.phase !== expected) {
      if (outcome.ok) {
        this.showToast(outcome.message ?? 'Done');
      }
      return;
    }

    if (outcome.ok) {
      this._dialog.set(null);
      this.showToast(outcome.message ?? 'Done');
      return;
    }

    this._dialog.set({
      ...dialog,
      // "We could not tell" is not the same as "it was refused", and saying the wrong one sends someone
      // to press the button again on a pump that is already running.
      phase: outcome.unknown ? 'unknown' : 'failed',
      failure: outcome.message ?? 'The device did not accept the command.',
    });
  }

  showToast(message: string): void {
    this._toast.set(message);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this._toast.set(null), 3200);
  }
}
