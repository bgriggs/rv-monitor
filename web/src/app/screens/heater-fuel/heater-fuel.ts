import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { DialogService } from '../../core/dialog.service';
import { EMPTY, barWidth, ms, num } from '../../core/format';
import { SOURCE } from '../../core/models';
import { StateService } from '../../core/state.service';

@Component({
  selector: 'app-heater-fuel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="columns" [class.stale-values]="!live()">
      <section class="card">
        <span class="eyebrow">Aux tank · diesel heater</span>
        @if (fuel(); as f) {
          <div class="tank-row">
            <div class="gauge">
              <div class="fill" [class]="'tone-' + f.tone" [style.height]="f.bar"></div>
              <div class="mark refill"></div>
              <div class="mark stop"></div>
            </div>
            <div class="read">
              <div class="level">
                <span class="mono level-value" [class]="'tone-' + f.tone" [class.tone-fg]="f.failsafe">
                  {{ f.level }}
                </span>
                <span class="level-unit">%</span>
              </div>
              <div class="note">smoothed · marks at 30 % refill and 90 % stop</div>
              <div class="state tone-fg" [class]="'tone-' + f.tone">{{ f.state }}</div>
              <div class="desc">{{ f.description }}</div>
            </div>
          </div>

          <div class="pair">
            <div class="inset">
              <div class="label">Pump</div>
              <div class="pair-value" [class]="f.pumpOn ? 'tone-ok tone-fg' : ''">{{ f.pumpOn ? 'On' : 'Off' }}</div>
            </div>
            <div class="inset">
              <div class="label">Mode</div>
              <div class="pair-value" [class]="f.manual ? 'tone-warn tone-fg' : ''">{{ f.manual ? 'Manual' : 'Auto' }}</div>
            </div>
          </div>

          @if (f.failsafe) {
            <div class="block tone-alarm">
              <span class="block-title tone-fg">Fail-safe tripped</span>
              <span class="block-body">
                The pump ran longer than its limit and locked itself out. Someone has to power-cycle the
                fuel controller in the RV — this will not clear on its own, and every pump control stays
                disabled until it does.
              </span>
            </div>
          }

          @if (staleBanner(); as banner) {
            <div class="banner-stale">{{ banner }}</div>
          }
        } @else {
          <p class="note">The fuel pump controller has not reported yet.</p>
        }
      </section>

      <section class="card">
        <span class="eyebrow">Manual pump control</span>

        @if (countdown(); as left) {
          <div class="countdown">
            <span class="countdown-label">Pump running — turns off automatically in</span>
            <span class="mono countdown-value">{{ left.text }}</span>
            <div class="countdown-bar">
              <div class="countdown-fill" [style.width]="left.bar"></div>
            </div>
          </div>
        }

        <div class="buttons">
          <button type="button" class="btn control" [disabled]="controlsDisabled()" (click)="pumpOn()">
            Pump ON <span class="control-note">· manual, {{ limitText() }} limit</span>
          </button>
          <button type="button" class="btn control" [disabled]="controlsDisabled()" (click)="pumpOff()">
            Pump OFF
          </button>
          <button type="button" class="btn btn-quiet control" [disabled]="controlsDisabled()" (click)="pumpAuto()">
            Return to Auto
          </button>
        </div>

        <div class="foot-note">{{ controlNote() }}</div>
      </section>
    </div>
  `,
  styles: `
    .columns {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(380px, 1fr));
      gap: 14px;
      max-width: 1200px;
      align-items: start;
    }

    .card {
      padding: 18px;
      gap: 15px;
    }

    .tank-row {
      display: flex;
      gap: 20px;
      align-items: center;
    }

    .gauge {
      flex: none;
      width: 62px;
      height: 180px;
      border: 1px solid var(--line);
      border-radius: 11px;
      background: var(--panel2);
      position: relative;
      overflow: hidden;
    }

    .fill {
      position: absolute;
      left: 0;
      right: 0;
      bottom: 0;
      background: var(--tone, var(--ok));
      opacity: 0.85;
    }

    .mark {
      position: absolute;
      left: 0;
      right: 0;
      height: 1px;
      background: var(--ink3);
    }

    .mark.refill {
      bottom: 30%;
    }

    .mark.stop {
      bottom: 90%;
    }

    .read {
      flex: 1;
      min-width: 0;
    }

    .level {
      display: flex;
      align-items: flex-end;
      gap: 5px;
      line-height: 0.9;
    }

    .level-value {
      font-size: 62px;
      color: var(--ink);
    }

    .level-unit {
      font-size: 22px;
      color: var(--ink3);
    }

    .read .note {
      margin-top: 6px;
    }

    .state {
      font-size: 19px;
      font-weight: 600;
      margin-top: 13px;
    }

    .desc {
      font-size: 13px;
      color: var(--ink2);
      margin-top: 5px;
      line-height: 1.55;
    }

    .pair {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 11px;
    }

    .label {
      font-size: 11px;
      color: var(--ink3);
    }

    .pair-value {
      font-size: 15px;
      font-weight: 600;
      margin-top: 3px;
      color: var(--ink);
    }

    .block-title {
      font-size: 14px;
      font-weight: 600;
    }

    .block-body {
      font-size: 12.5px;
      color: var(--ink);
      line-height: 1.55;
    }

    .countdown {
      border: 1px solid var(--ok);
      background: color-mix(in oklab, var(--ok) 14%, var(--panel));
      border-radius: 12px;
      padding: 15px;
      display: flex;
      flex-direction: column;
      gap: 7px;
    }

    .countdown-label {
      font-size: 12.5px;
      color: var(--ink2);
    }

    .countdown-value {
      font-size: 46px;
      color: var(--ok);
      line-height: 1;
    }

    .countdown-bar {
      height: 6px;
      border-radius: 999px;
      background: var(--panel2);
      overflow: hidden;
    }

    .countdown-fill {
      height: 100%;
      background: var(--ok);
    }

    .buttons {
      display: flex;
      flex-direction: column;
      gap: 9px;
    }

    .control {
      padding: 14px;
      border-radius: 11px;
      font-size: 14.5px;
      text-align: left;
    }

    .control-note {
      font-weight: 400;
      color: var(--ink2);
      font-size: 12.5px;
    }

    .foot-note {
      font-size: 12px;
      color: var(--ink3);
      line-height: 1.55;
      border-top: 1px solid var(--line);
      padding-top: 12px;
    }
  `,
})
export class HeaterFuelScreen {
  private readonly state = inject(StateService);
  private readonly dialogs = inject(DialogService);

  protected readonly live = computed(() => this.state.isLive(SOURCE.fuelPump));

  protected readonly staleBanner = computed(() => {
    const status = this.state.status(SOURCE.fuelPump);
    if (status === 'online') {
      return null;
    }
    return status === 'offline'
      ? 'The fuel pump controller is offline — these are the last values it sent.'
      : 'The fuel pump controller is stale — no report for over 15 s.';
  });

  protected readonly fuel = computed(() => {
    const f = this.state.state()?.fuelPump;
    if (!f) {
      return null;
    }

    const stale = !this.state.isLive(SOURCE.fuelPump);
    return {
      level: num(f.levelPct, 1),
      bar: barWidth(f.levelPct),
      state: f.state,
      pumpOn: f.pumpOn,
      manual: f.manual,
      failsafe: f.failsafe,
      tone: f.failsafe
        ? 'alarm'
        : stale
          ? 'stale'
          : f.state === 'Pumping'
            ? 'ok'
            : f.state.includes('retry')
              ? 'warn'
              : 'calm',
      description: this.description(f.state),
    };
  });

  protected readonly controlsDisabled = computed(
    () => !this.state.isLive(SOURCE.fuelPump) || (this.state.state()?.fuelPump?.failsafe ?? false),
  );

  protected readonly limitText = computed(() => {
    const limit = this.state.state()?.fuelPump?.manualRunLimitSecs;
    return limit === null || limit === undefined
      ? 'its'
      : `${Math.floor(limit / 60)} min ${limit % 60} s`;
  });

  /** Counts down only for a run the dashboard is bounding — the backend enforces the same limit. */
  protected readonly countdown = computed(() => {
    const f = this.state.state()?.fuelPump;
    if (!f?.pumpOn || !f.manual || f.manualRunSecs === null || !f.manualRunLimitSecs) {
      return null;
    }

    const remaining = Math.max(0, f.manualRunLimitSecs - f.manualRunSecs);
    return {
      text: ms(remaining),
      bar: `${Math.round((remaining / f.manualRunLimitSecs) * 100)}%`,
    };
  });

  protected readonly controlNote = computed(() => {
    if (this.state.state()?.fuelPump?.failsafe) {
      return 'All pump controls are disabled while the fail-safe is tripped.';
    }
    if (!this.state.isLive(SOURCE.fuelPump)) {
      return 'Controls are disabled while the controller is not reporting.';
    }
    return (
      `Every pump command asks for confirmation first, then shows pending until the controller reports `
      + `back. A manual run ends itself at ${this.limitText()}, well short of the four minutes that would `
      + `latch the fail-safe.`
    );
  });

  protected pumpOn(): void {
    this.dialogs.open({
      title: 'Run the transfer pump?',
      message:
        `This fills the Aux Tank from the main tank and puts the controller in Manual. It stops `
        + `automatically after ${this.limitText()} — the controller latches a fail-safe at four minutes, `
        + `and clearing that needs a physical power cycle in the RV.`,
      cta: 'Pump ON',
      tone: 'ok',
      pendingLabel: 'Starting the pump…',
      run: async () => this.state.send('/api/fuel-pump/on'),
    });
  }

  protected pumpOff(): void {
    this.dialogs.open({
      title: 'Stop the pump?',
      message: 'The pump stops and the controller stays in Manual until you return it to Auto.',
      cta: 'Pump OFF',
      tone: 'alarm',
      pendingLabel: 'Stopping the pump…',
      run: async () => this.state.send('/api/fuel-pump/off'),
    });
  }

  protected pumpAuto(): void {
    const level = this.state.state()?.fuelPump?.levelPct;
    this.dialogs.open({
      title: 'Return the pump to Auto?',
      message:
        level !== null && level !== undefined && level < 30
          ? `The controller takes over again. The tank is at ${num(level, 1)} %, below the 30 % refill `
            + 'point, so it will start a fill straight away.'
          : 'The controller takes over again and refills the tank by itself below 30 %.',
      cta: 'Return to Auto',
      tone: 'ok',
      pendingLabel: 'Handing the pump back…',
      run: async () => this.state.send('/api/fuel-pump/auto'),
    });
  }

  private description(state: string): string {
    switch (state) {
      case 'Idle':
        return 'Full enough. The pump refills automatically below 30 %.';
      case 'Pumping':
        return 'Refilling from the main tank. Stops at 90 % or after 3 minutes.';
      case 'Waiting to retry (1 h)':
        return 'A refill did not finish. Trying again in an hour.';
      case 'Waiting to retry (6 h)':
        return 'Refills keep failing. Check the fuel supply.';
      case 'Manual':
        return 'You are controlling the pump. It returns to Auto on its own.';
      case 'Fail-safe tripped':
        return 'The pump ran too long and locked out. It needs a power cycle.';
      default:
        return EMPTY;
    }
  }

}
