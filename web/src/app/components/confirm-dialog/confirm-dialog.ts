import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  effect,
  inject,
  viewChild,
} from '@angular/core';
import { DialogOption, DialogService } from '../../core/dialog.service';

@Component({
  selector: 'app-confirm-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(document:keydown)': 'onKeydown($event)',
  },
  template: `
    @if (dialog(); as d) {
      <div class="overlay" (click)="backdrop($event)">
        <div #panel class="panel" role="dialog" aria-modal="true" aria-labelledby="dialog-title" tabindex="-1">
          <div class="title" [class.failed]="d.phase === 'failed'" [class.unknown]="d.phase === 'unknown'" id="dialog-title">
            {{ heading() }}
          </div>
          <div class="message">{{ d.phase === 'pending' ? d.pendingLabel : d.message }}</div>

          @if (d.phase === 'options') {
            <div class="options">
              @for (option of d.options ?? []; track option.label) {
                <button type="button" class="option" (click)="choose(option)">
                  {{ option.label }}
                  @if (option.note) {
                    <span class="option-note">{{ option.note }}</span>
                  }
                </button>
              }
            </div>
            <div class="actions">
              <button type="button" class="btn btn-quiet" (click)="close()">Cancel</button>
            </div>
          }

          @if (d.phase === 'confirm' && d.input) {
            <div class="input-row">
              <label class="input-label" for="dialog-input">{{ d.input.label }}</label>
              <div class="input-field">
                <input
                  id="dialog-input"
                  [type]="d.input.type ?? 'text'"
                  class="mono"
                  [value]="d.input.value ?? ''"
                  [placeholder]="d.input.placeholder ?? ''"
                  (input)="setInput($event)"
                  (keydown.enter)="confirm()"
                />
                <span class="input-unit">{{ d.input.unit }}</span>
              </div>
              @if (d.inputError) {
                <div class="input-error" role="alert">{{ d.inputError }}</div>
              }
            </div>
          }

          @if (d.phase === 'pending') {
            <div class="pending" role="status">
              <span class="spinner"></span>
              <span class="pending-label">{{ d.pendingLabel }}</span>
            </div>
          }

          @if (d.phase === 'failed' || d.phase === 'unknown') {
            <div class="failure" [class.unknown]="d.phase === 'unknown'" role="alert">{{ d.failure }}</div>
          }

          @if (d.phase === 'confirm') {
            <div class="actions">
              <button type="button" class="btn btn-quiet" (click)="close()">Cancel</button>
              <button
                type="button"
                class="btn"
                [class.btn-primary]="d.tone === 'ok'"
                [class.btn-danger]="d.tone === 'alarm'"
                (click)="confirm()"
              >
                {{ d.cta }}
              </button>
            </div>
          }

          @if (d.phase === 'failed' || d.phase === 'unknown') {
            <div class="actions">
              <button type="button" class="btn" (click)="close()">Close</button>
            </div>
          }
        </div>
      </div>
    }

    @if (toast(); as message) {
      <div class="toast" role="status">{{ message }}</div>
    }
  `,
  styles: `
    .overlay {
      position: fixed;
      inset: 0;
      background: oklch(0.12 0.01 250 / 0.66);
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 24px;
      z-index: 50;
    }

    .panel {
      width: 460px;
      max-width: 100%;
      background: var(--panel);
      border: 1px solid var(--line);
      border-radius: 16px;
      padding: 22px;
      display: flex;
      flex-direction: column;
      gap: 14px;
      box-shadow: 0 24px 60px oklch(0 0 0 / 0.45);
    }

    .panel:focus {
      outline: none;
    }

    .title {
      font-size: 19px;
      font-weight: 600;
      letter-spacing: -0.01em;
      color: var(--ink);
    }

    .title.failed {
      color: var(--alarm);
    }

    .title.unknown {
      color: var(--warn);
    }

    .message {
      font-size: 13.5px;
      color: var(--ink2);
      line-height: 1.6;
    }

    .options {
      display: flex;
      flex-direction: column;
      gap: 8px;
    }

    /* 48 px like every target on the wall panel, which is where these get tapped most — in the dark. */
    .option {
      min-height: 48px;
      padding: 13px;
      border-radius: 11px;
      border: 1px solid var(--line);
      background: var(--panel2);
      color: var(--ink);
      font-size: 14px;
      font-weight: 600;
      text-align: left;
    }

    .option:hover {
      border-color: var(--ok);
      color: var(--ok);
    }

    .option-note {
      font-weight: 400;
      color: var(--ink3);
      font-size: 12.5px;
      margin-left: 6px;
    }

    .input-row {
      display: flex;
      flex-direction: column;
      gap: 7px;
    }

    .input-label {
      font-size: 12.5px;
      color: var(--ink2);
      line-height: 1.5;
    }

    .input-field {
      display: flex;
      align-items: center;
      gap: 9px;
    }

    /* 48 px like every other target on the wall panel: for the Wake Target this is what you tap to open
       the time picker. */
    .input-field input {
      flex: 1;
      min-height: 48px;
      padding: 10px 11px;
      border-radius: 9px;
      border: 1px solid var(--line);
      background: var(--panel2);
      color: var(--ink);
      font-size: 15px;
      text-align: right;
    }

    .input-unit {
      width: 26px;
      font-size: 12.5px;
      color: var(--ink3);
    }

    .input-error {
      font-size: 12.5px;
      color: var(--alarm);
      line-height: 1.5;
    }

    .pending {
      display: flex;
      align-items: center;
      gap: 11px;
      padding: 12px;
      border-radius: 11px;
      border: 1px solid var(--line);
      background: var(--panel2);
    }

    .pending-label {
      font-size: 13.5px;
      color: var(--ink);
    }

    .failure {
      padding: 12px;
      border-radius: 11px;
      border: 1px solid var(--alarm);
      background: color-mix(in oklab, var(--alarm) 14%, var(--panel));
      font-size: 13px;
      color: var(--alarm);
      line-height: 1.5;
    }

    /* "We could not tell" is a warning, not a failure: the device may well have acted. */
    .failure.unknown {
      border-color: var(--warn);
      background: color-mix(in oklab, var(--warn) 14%, var(--panel));
      color: var(--warn);
    }

    .actions {
      display: flex;
      gap: 10px;
      justify-content: flex-end;
    }

    .actions .btn {
      min-height: 48px;
      padding: 11px 18px;
    }

    .toast {
      position: fixed;
      bottom: 20px;
      left: 50%;
      transform: translateX(-50%);
      padding: 11px 18px;
      border-radius: 999px;
      border: 1px solid var(--line);
      background: var(--panel);
      color: var(--ink);
      font-size: 13px;
      box-shadow: 0 10px 30px oklch(0 0 0 / 0.35);
      z-index: 60;
    }
  `,
})
export class ConfirmDialog {
  private readonly dialogs = inject(DialogService);
  private readonly panel = viewChild<ElementRef<HTMLElement>>('panel');

  protected readonly dialog = this.dialogs.dialog;
  protected readonly toast = this.dialogs.toast;

  protected readonly heading = computed(() => {
    const dialog = this.dialog();
    if (!dialog) {
      return '';
    }
    if (dialog.phase === 'failed') {
      return 'Not applied';
    }
    return dialog.phase === 'unknown' ? 'Not confirmed' : dialog.title;
  });

  constructor() {
    // Move focus into the dialog when it opens, so the keyboard follows the eye.
    effect(() => {
      const open = this.dialog();
      const panel = this.panel()?.nativeElement;
      if (open && panel) {
        panel.focus();
      }
    });
  }

  protected choose(option: DialogOption): void {
    this.dialogs.choose(option);
  }

  protected setInput(event: Event): void {
    this.dialogs.setInput((event.target as HTMLInputElement).value);
  }

  protected close(): void {
    this.dialogs.close();
  }

  protected confirm(): void {
    void this.dialogs.confirm();
  }

  protected onKeydown(event: KeyboardEvent): void {
    const dialog = this.dialog();
    if (!dialog) {
      return;
    }

    // Escape cancels, except while a command is in flight — there would be nothing to cancel, and the
    // outcome still has to be shown.
    if (event.key === 'Escape' && dialog.phase !== 'pending') {
      event.preventDefault();
      this.close();
      return;
    }

    // Keep Tab inside the dialog while it is open.
    if (event.key === 'Tab') {
      const panel = this.panel()?.nativeElement;
      if (!panel) {
        return;
      }

      const focusable = panel.querySelectorAll<HTMLElement>('button, input, [href], [tabindex]:not([tabindex="-1"])');
      if (focusable.length === 0) {
        return;
      }

      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      const active = document.activeElement;

      if (!event.shiftKey && (active === last || active === panel)) {
        event.preventDefault();
        first.focus();
      } else if (event.shiftKey && (active === first || active === panel)) {
        event.preventDefault();
        last.focus();
      }
    }
  }

  /** Clicking the backdrop cancels, but only before anything has been sent. */
  protected backdrop(event: MouseEvent): void {
    if (event.target === event.currentTarget && this.dialog()?.phase !== 'pending') {
      this.dialogs.close();
    }
  }
}
