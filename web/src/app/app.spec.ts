import { provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { App } from './app';
import { RvState, SourceHealth, SourceStatus } from './core/models';
import { StateService } from './core/state.service';

function health(key: string, name: string, status: SourceStatus): SourceHealth {
  return { key, name, detail: '', status, lastMessageAt: '2026-09-16T11:59:00Z' };
}

function stubState(sources: SourceHealth[]): RvState {
  return {
    asOf: '2026-09-16T12:00:00Z',
    sources: Object.fromEntries(sources.map((s) => [s.key, s])),
    battery: null,
    dcSystem: null,
    pv: null,
    inverter: null,
    acLoads: null,
    acInput: null,
    generator: null,
    temperatures: [],
    circulate: null,
    tankHeat: null,
    fuelPump: null,
    dieselHeater: null,
  };
}

/** A StateService that never opens a connection, so the shell can be rendered in a test. */
function fakeState(connected: boolean, sources: SourceHealth[]) {
  const state = signal(stubState(sources));
  return {
    state,
    connected: signal(connected),
    now: signal(Date.parse('2026-09-16T12:00:00Z')),
    sources: signal(sources),
    status: (key: string) => (connected ? (state().sources[key]?.status ?? 'offline') : 'offline'),
    isLive: (key: string) => connected && state().sources[key]?.status === 'online',
    send: async () => ({ ok: true }),
  };
}

async function render(connected: boolean, sources: SourceHealth[]) {
  await TestBed.configureTestingModule({
    imports: [App],
    providers: [
      provideZonelessChangeDetection(),
      provideRouter([]),
      { provide: StateService, useValue: fakeState(connected, sources) },
    ],
  }).compileComponents();

  const fixture = TestBed.createComponent(App);
  await fixture.whenStable();
  return fixture;
}

describe('App shell', () => {
  it('shows the design’s screens in its order, plus the wall panel', async () => {
    const fixture = await render(true, [health('victron', 'Victron system', 'online')]);
    const labels = Array.from(fixture.nativeElement.querySelectorAll('.nav-label')).map((el) =>
      (el as HTMLElement).textContent?.trim(),
    );

    expect(labels).toEqual([
      'Overview',
      'Phone view',
      'Wall panel',
      'Power',
      'Generator',
      'Temperatures',
      'Freeze protection',
      'Heater fuel',
      'Diesel heater',
      'System health',
    ]);
  });

  it('stays quiet when every source is online', async () => {
    const fixture = await render(true, [
      health('victron', 'Victron system', 'online'),
      health('circ', 'Circulation controller', 'online'),
    ]);

    expect(fixture.nativeElement.querySelector('.alert-strip')).toBeNull();
  });

  it('raises a pill for a stale source', async () => {
    const fixture = await render(true, [
      health('victron', 'Victron system', 'online'),
      health('circ', 'Circulation controller', 'stale'),
    ]);

    const text = fixture.nativeElement.querySelector('.alert-strip')?.textContent ?? '';
    expect(text).toContain('Circulation controller');
    expect(text).toContain('stale');
  });

  it('replaces the per-source pills with one honest alert when our own feed is down', async () => {
    const fixture = await render(false, [
      health('victron', 'Victron system', 'online'),
      health('circ', 'Circulation controller', 'online'),
    ]);

    const pills = fixture.nativeElement.querySelectorAll('.alert-strip .pill');
    // With the feed down we cannot speak for any source, so a row of guesses become one statement.
    expect(pills).toHaveLength(1);
    expect(pills[0].textContent).toContain('Dashboard feed lost');
  });
});
