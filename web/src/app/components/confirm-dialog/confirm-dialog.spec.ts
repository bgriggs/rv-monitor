import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { DialogService } from '../../core/dialog.service';
import { ConfirmDialog } from './confirm-dialog';

/**
 * The dialog component itself, which every input dialog shares — the Fuel Depth measurement and the Wake
 * Target time among them. These pin down the browser-event behavior that the service tests cannot see.
 */
async function render() {
  TestBed.resetTestingModule();
  TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });
  const fixture = TestBed.createComponent(ConfirmDialog);
  const dialogs = TestBed.inject(DialogService);
  await fixture.whenStable();

  const input = () => fixture.nativeElement.querySelector('#dialog-input') as HTMLInputElement | null;
  const error = () => (fixture.nativeElement.querySelector('.input-error') as HTMLElement | null)?.textContent?.trim();
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
  };
  return { fixture, dialogs, input, error, settle };
}

function depthDialog(dialogs: DialogService) {
  dialogs.open({
    title: 'Record a fuel measurement',
    message: '',
    cta: 'Record',
    tone: 'ok',
    pendingLabel: 'Recording…',
    input: {
      label: 'Fuel Depth',
      unit: 'cm',
      validate: (raw) => (Number(raw) > 0 && Number(raw) <= 23.5 ? null : 'The Aux Tank is 23.5 cm deep inside.'),
    },
    run: async () => ({ ok: true }),
  });
}

describe('ConfirmDialog', () => {
  it('keeps a validation error on screen after Enter, even when the browser then fires change', async () => {
    const { dialogs, input, error, settle } = await render();
    depthDialog(dialogs);
    await settle();

    const field = input()!;
    field.value = '30';
    field.dispatchEvent(new Event('input'));
    field.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    // Chromium commits a changed text field with a change event AFTER the Enter keydown. A change handler
    // that wrote the value back cleared the error the instant it appeared.
    field.dispatchEvent(new Event('change'));
    await settle();

    expect(error()).toBe('The Aux Tank is 23.5 cm deep inside.');
  });

  it('starts a plain input empty and as text', async () => {
    const { dialogs, input, settle } = await render();
    depthDialog(dialogs);
    await settle();

    expect(input()!.type).toBe('text');
    expect(input()!.value).toBe('');
  });

  it('opens a time input on the value it was given', async () => {
    const { dialogs, input, settle } = await render();
    dialogs.open({
      title: 'Set the Wake Target time',
      message: '',
      cta: 'Save',
      tone: 'ok',
      pendingLabel: 'Sending…',
      input: { label: 'Wake Target time', unit: '', type: 'time', value: '07:30', validate: () => null },
      run: async () => ({ ok: true }),
    });
    await settle();

    expect(input()!.type).toBe('time');
    expect(input()!.value).toBe('07:30');
  });

  it('does not write the field back while it is being edited', async () => {
    const { dialogs, input, settle } = await render();
    dialogs.open({
      title: 'Set the Wake Target time',
      message: '',
      cta: 'Save',
      tone: 'ok',
      pendingLabel: 'Sending…',
      input: { label: 'Wake Target time', unit: '', type: 'time', value: '07:30', validate: () => null },
      run: async () => ({ ok: true }),
    });
    await settle();

    // What the user has on screen, part-way through retyping the hour.
    const field = input()!;
    field.value = '05:15';
    // A desktop time field reports '' while any segment is empty. Binding the field to that edited value
    // wrote '' straight back into it and wiped every segment the user still had.
    dialogs.setInput('');
    await settle();

    expect(input()!.value).toBe('05:15');
  });
});
