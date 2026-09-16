import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ControlsService } from '../../core/controls.service';
import { EMPTY, atDateTime, hm, num } from '../../core/format';
import { SOURCE } from '../../core/models';
import { StateService } from '../../core/state.service';

interface Row {
  k: string;
  v: string;
}

@Component({
  selector: 'app-generator',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid12" [class.stale-values]="!live()">
      <section class="card span5">
        <span class="eyebrow">Generator</span>
        @if (generator(); as g) {
          <div class="state-row">
            <span class="dot xl" [class]="'tone-' + g.tone" [class.pulse]="g.pulse"></span>
            <span class="state tone-fg" [class]="'tone-' + g.tone">{{ g.state }}</span>
          </div>
          <div class="because">{{ g.because }}</div>

          @if (g.isError) {
            <div class="block tone-alarm">
              <span class="block-title tone-fg">Start failed — the generator reported an error</span>
              <span class="block-body">
                The Victron system asked it to start and it did not come up. Check fuel and the
                generator's own panel, then clear the error there before retrying.
              </span>
            </div>
          }

          @if (g.timer) {
            <div class="inset timer">
              <span class="timer-label">Stops automatically in</span>
              <span class="mono timer-value">{{ g.timer }}</span>
            </div>
          }

          @if (g.startedByAutoStart) {
            <div class="block tone-warn">
              <span class="block-body">
                <b class="tone-fg">Started by auto-start.</b> Stopping now may not hold: while the battery
                is below {{ g.stopSoc }} % the system can start it again. Disable auto-start first if you
                want it to stay off.
              </span>
            </div>
          }

          <div class="grow"></div>

          <div class="controls">
            @if (g.canStart) {
              <button type="button" class="btn btn-primary wide" [disabled]="!live()" (click)="openStart()">
                Start…
              </button>
            }
            @if (g.canStop) {
              <button type="button" class="btn wide" [disabled]="!live()" (click)="openStop()">Stop…</button>
            }
          </div>

          @if (staleBanner(); as banner) {
            <div class="banner-stale">{{ banner }} — controls disabled</div>
          }
        } @else {
          <p class="note">No generator service is reporting.</p>
        }
      </section>

      <section class="card span4">
        <span class="eyebrow">History</span>
        <div class="rows">
          @for (row of history(); track row.k) {
            <div class="row">
              <span>{{ row.k }}</span>
              <span class="v">{{ row.v }}</span>
            </div>
          }
        </div>
        @if (staleBanner(); as banner) {
          <div class="banner-stale">{{ banner }} — these are its last figures</div>
        }
      </section>

      <section class="card span3">
        <span class="eyebrow">Auto-start</span>
        @if (autoStart(); as a) {
          <div class="auto-head">
            <span class="dot lg" [class]="'tone-' + a.tone"></span>
            <span class="auto-state tone-fg" [class]="'tone-' + a.tone">{{ a.label }}</span>
          </div>
          <div class="auto-detail">{{ a.detail }}</div>
          <div class="rows">
            <div class="row">
              <span>Quiet hours</span>
              <span class="v" [class]="a.quietActive ? 'tone-warn tone-fg' : ''">{{ a.quiet }}</span>
            </div>
          </div>
        } @else {
          <p class="note">Unknown.</p>
        }
      </section>
    </div>
  `,
  styles: `
    .span3 {
      grid-column: span 3;
    }
    .span4 {
      grid-column: span 4;
    }
    .span5 {
      grid-column: span 5;
    }

    .card {
      padding: 18px;
      gap: 14px;
    }

    .state-row {
      display: flex;
      align-items: center;
      gap: 11px;
    }

    .state {
      font-size: 38px;
      font-weight: 600;
      letter-spacing: -0.02em;
      line-height: 1;
    }

    .because {
      font-size: 13.5px;
      color: var(--ink2);
      line-height: 1.55;
    }

    .block-title {
      font-size: 13.5px;
      font-weight: 600;
    }

    .block-body {
      font-size: 12.5px;
      color: var(--ink);
      line-height: 1.55;
    }

    .timer {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      flex-wrap: wrap;
      padding: 13px;
    }

    .timer-label {
      font-size: 12.5px;
      color: var(--ink2);
    }

    .timer-value {
      font-size: 30px;
      color: var(--ink);
    }

    .grow {
      flex: 1;
    }

    .auto-head {
      display: flex;
      align-items: center;
      gap: 9px;
    }

    .auto-state {
      font-size: 16px;
      font-weight: 600;
    }

    .auto-detail {
      font-size: 13px;
      color: var(--ink2);
      line-height: 1.6;
    }

    .controls {
      display: flex;
      gap: 10px;
    }

    .wide {
      flex: 1;
      padding: 14px;
      border-radius: 11px;
      font-size: 14.5px;
    }
  `,
})
export class GeneratorScreen {
  private readonly state = inject(StateService);
  private readonly controls = inject(ControlsService);

  protected readonly live = computed(() => this.state.isLive(SOURCE.victron));

  /** Start first asks how long, as the design does, then confirms the choice. */
  protected openStart(): void {
    this.controls.startGenerator();
  }

  protected openStop(): void {
    this.controls.stopGenerator();
  }

  protected readonly staleBanner = computed(() => {
    const status = this.state.status(SOURCE.victron);
    if (status === 'online') {
      return null;
    }
    return status === 'offline' ? 'Victron system offline' : 'Victron system stale';
  });

  protected readonly generator = computed(() => {
    const g = this.state.state()?.generator;
    if (!g) {
      return null;
    }

    const stale = !this.state.isLive(SOURCE.victron);
    return {
      state: g.state,
      tone: stale
        ? 'stale'
        : g.state === 'Error'
          ? 'alarm'
          : g.state === 'Running'
            ? 'ok'
            : g.state === 'Stopped'
              ? 'dim'
              : 'warn',
      pulse: g.state === 'Running' || g.state === 'Warming up' || g.state === 'Cooling down',
      isError: g.state === 'Error',
      because: this.because(g.state, g.runningBy, g.lastStartAt, g.autoStartSoc),
      // hm, not mm:ss — a two-hour timed run would otherwise read "120:00".
      timer: g.state === 'Running' && (g.manualTimerSecs ?? 0) > 0 ? hm(g.manualTimerSecs) : null,
      startedByAutoStart: g.startedByAutoStart && (g.state === 'Running' || g.state === 'Warming up'),
      stopSoc: num(g.autoStopSoc, 0),
      canStart: g.canStart,
      canStop: g.canStop,
    };
  });

  protected readonly history = computed<Row[]>(() => {
    const g = this.state.state()?.generator;
    if (!g) {
      return [];
    }

    return [
      { k: 'Current run time', v: g.state === 'Stopped' ? EMPTY : hm(g.runtimeSecs) },
      { k: "Today's run time", v: hm(g.todayRuntimeSecs) },
      { k: 'Total hours', v: g.totalRuntimeHours === null ? EMPTY : `${num(g.totalRuntimeHours, 0)} h` },
      { k: 'Last started', v: atDateTime(g.lastStartAt) },
      { k: 'Timer', v: (g.manualTimerSecs ?? 0) > 0 ? `${hm(g.manualTimerSecs)} left` : EMPTY },
    ];
  });

  protected readonly autoStart = computed(() => {
    const g = this.state.state()?.generator;
    if (!g) {
      return null;
    }

    return {
      label: g.autoStartEnabled ? 'Enabled' : 'Disabled',
      tone: g.autoStartEnabled ? 'ok' : 'dim',
      detail:
        g.autoStartSoc === null || g.autoStopSoc === null
          ? 'Start and stop thresholds are not reported.'
          : `Starts at ${num(g.autoStartSoc, 0)} % state of charge, stops at ${num(g.autoStopSoc, 0)} %.`,
      quiet: g.quietHours ? 'Active' : 'Not active',
      quietActive: g.quietHours,
    };
  });

  private because(
    state: string,
    runningBy: string | null,
    lastStartAt: string | null,
    autoStartSoc: number | null,
  ): string {
    if (state === 'Stopped') {
      const last = lastStartAt ? `Last started ${atDateTime(lastStartAt)}.` : 'No recorded start.';
      return autoStartSoc === null ? last : `${last} Auto-start armed at ${num(autoStartSoc, 0)} % SOC.`;
    }
    if (state === 'Error') {
      return 'Auto-start requested a run and the generator did not come up.';
    }
    return `Running because: ${runningBy ?? 'Manual'}.`;
  }
}
