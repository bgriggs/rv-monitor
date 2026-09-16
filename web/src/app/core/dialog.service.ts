import { Injectable, signal } from '@angular/core';
import { CommandOutcome } from './state.service';

export type DialogPhase = 'options' | 'confirm' | 'pending' | 'failed' | 'unknown';

export interface DialogOption {
  label: string;
  note?: string;
  /** Passed back to run() when this option is chosen. */
  value?: unknown;
}

export interface DialogRequest {
  title: string;
  message: string;
  cta: string;
  tone: 'ok' | 'alarm';
  pendingLabel: string;
  /** Offered first, as the generator's duration choice is. */
  options?: DialogOption[];
  /** A single value to collect, as the Fuel Depth measurement does. */
  input?: { label: string; unit: string; placeholder?: string; validate: (raw: string) => string | null };
  run: (choice: { option?: DialogOption; input?: string }) => Promise<CommandOutcome>;
}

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
      phase: request.options?.length ? 'options' : 'confirm',
      inputValue: '',
      inputError: null,
      failure: null,
    });
  }

  choose(option: DialogOption): void {
    const dialog = this._dialog();
    if (!dialog) {
      return;
    }
    this._dialog.set({ ...dialog, chosen: option, phase: 'confirm' });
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
    if (!dialog || dialog.phase === 'pending') {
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
    const outcome = await dialog.run({ option: dialog.chosen, input: dialog.inputValue });

    // The dialog may have been closed, or replaced by another, while the device was thinking.
    if (this._dialog()?.id !== dialog.id) {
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
