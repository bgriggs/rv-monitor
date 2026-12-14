import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { deriveAlerts } from '../../core/alerts';
import { EMPTY, barWidth, num, signedAmps, temp, volts, watts } from '../../core/format';
import { SOURCE } from '../../core/models';
import { StateService } from '../../core/state.service';

@Component({
  selector: 'app-phone',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="wrap">
      <div class="frame">
        <div class="status-bar mono">
          {{ clock() }}<span class="muted">Boondock</span>
        </div>

        <div class="scroll">
          @for (alert of alerts(); track alert.key) {
            <div class="alert" [class]="'tone-' + alert.tone">
              <span class="dot"></span>
              <span class="alert-label tone-fg">{{ alert.label }}</span>
              <span class="alert-detail">{{ alert.detail }}</span>
            </div>
          }

          <div class="tile" [class.stale-values]="victronStale()">
            <div class="tile-head">
              <span class="eyebrow">Battery</span>
              <span class="battery-state tone-fg" [class]="'tone-' + battery().tone">{{ battery().state }}</span>
            </div>
            <div class="soc">
              <span class="mono soc-value">{{ battery().soc }}</span>
              <span class="soc-unit">%</span>
            </div>
            <div class="bar">
              <div class="bar-fill" [class]="'tone-' + battery().tone" [style.width]="battery().bar"></div>
            </div>
            <div class="triple mono">
              <span>{{ battery().volts }} V</span>
              <span>{{ battery().amps }} A</span>
              <span>{{ battery().watts }} W</span>
            </div>
            @if (victronStale()) {
              <div class="banner-stale">Victron system not reporting — this is its last reading.</div>
            }
          </div>

          <div class="tile row">
            <span class="dot lg" [class]="'tone-' + generator().tone" [class.pulse]="generator().pulse"></span>
            <div class="grow">
              <div class="gen-state tone-fg" [class]="'tone-' + generator().tone">
                Generator {{ generator().state }}
              </div>
              <div class="gen-because">{{ generator().because }}</div>
            </div>
            <a class="btn open" routerLink="/generator">Open</a>
          </div>

          <div class="quad" [class.stale-values]="victronStale()">
            <div class="tile small">
              <div class="label">Solar</div>
              <div class="mono quad-value">{{ power().solar }}<span class="unit"> W</span></div>
            </div>
            <div class="tile small">
              <div class="label">{{ power().inputLabel }}</div>
              <div class="mono quad-value">{{ power().input }}<span class="unit"> W</span></div>
            </div>
            <div class="tile small">
              <div class="label">AC loads</div>
              <div class="mono quad-value">{{ power().acLoads }}<span class="unit"> W</span></div>
            </div>
            <div class="tile small">
              <div class="label">DC loads</div>
              <div class="mono quad-value">{{ power().dc }}<span class="unit"> W</span></div>
            </div>
          </div>

          <div class="tile">
            <span class="eyebrow">Freeze protection</span>
            @for (row of freeze(); track row.k) {
              <div class="line">
                <span class="line-key">{{ row.k }}</span>
                <span class="line-value" [class]="'tone-' + row.tone" [class.tone-fg]="row.tone !== 'calm'">
                  {{ row.v }}
                </span>
              </div>
            }
          </div>

          <div class="tile temps">
            @for (sensor of keyTemps(); track sensor.name) {
              <div>
                <div class="label">{{ sensor.name }}</div>
                <div class="mono temp-value" [class]="'tone-' + sensor.tone" [class.tone-fg]="sensor.tone !== 'calm'">
                  {{ sensor.temp }}°
                </div>
              </div>
            }
          </div>
        </div>
      </div>

      <div class="aside">
        <div class="eyebrow">390 × 844</div>
        <p>
          The same priorities, stacked: alerts, battery, the generator with its entry point, the four
          power numbers, a freeze-protection summary and the key temperatures. Controls on the phone are
          at least 44 px and use the same confirmation flow as the desktop screens.
        </p>
      </div>
    </div>
  `,
  styles: `
    .wrap {
      display: flex;
      gap: 28px;
      align-items: flex-start;
      flex-wrap: wrap;
    }

    .frame {
      width: 390px;
      height: 844px;
      flex: none;
      border: 1px solid var(--line);
      border-radius: 30px;
      background: var(--bg);
      overflow: hidden;
      display: flex;
      flex-direction: column;
      box-shadow: var(--shadow);
    }

    .status-bar {
      flex: none;
      height: 38px;
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 0 20px;
      font-size: 12px;
      color: var(--ink2);
    }

    .scroll {
      flex: 1;
      overflow: auto;
      padding: 0 14px 18px;
      display: flex;
      flex-direction: column;
      gap: 11px;
    }

    .alert {
      display: flex;
      align-items: center;
      gap: 9px;
      padding: 10px 12px;
      border-radius: 11px;
      border: 1px solid var(--tone);
      background: color-mix(in oklab, var(--tone) 13%, var(--panel));
    }

    .alert-label {
      font-size: 13px;
      font-weight: 600;
      white-space: nowrap;
    }

    .alert-detail {
      font-size: 12.5px;
      color: var(--ink2);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .tile {
      border: 1px solid var(--line);
      background: var(--panel);
      border-radius: 14px;
      padding: 14px;
      display: flex;
      flex-direction: column;
      gap: 9px;
    }

    .tile.row {
      flex-direction: row;
      align-items: center;
      gap: 12px;
    }

    .tile.small {
      padding: 13px;
      gap: 2px;
    }

    .tile-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 10px;
      flex-wrap: wrap;
    }

    .battery-state {
      font-size: 12px;
      font-weight: 600;
      white-space: nowrap;
    }

    .soc {
      display: flex;
      align-items: flex-end;
      gap: 5px;
      line-height: 0.9;
    }

    .soc-value {
      font-size: 58px;
      color: var(--ink);
    }

    .soc-unit {
      font-size: 21px;
      color: var(--ink3);
    }

    .bar {
      height: 7px;
      border-radius: 999px;
      background: var(--panel2);
      overflow: hidden;
    }

    .bar-fill {
      height: 100%;
      background: var(--tone, var(--ok));
    }

    .triple {
      display: flex;
      justify-content: space-between;
      font-size: 15px;
      color: var(--ink);
    }

    .grow {
      flex: 1;
      min-width: 0;
    }

    .gen-state {
      font-size: 16px;
      font-weight: 600;
    }

    .gen-because {
      font-size: 12px;
      color: var(--ink2);
      margin-top: 2px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .open {
      flex: none;
      min-height: 44px;
      padding: 11px 14px;
      font-size: 13px;
      text-decoration: none;
      display: flex;
      align-items: center;
    }

    .quad {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 11px;
    }

    .label {
      font-size: 11px;
      color: var(--ink3);
    }

    .quad-value {
      font-size: 26px;
      color: var(--ink);
    }

    .unit {
      font-size: 12px;
      color: var(--ink3);
    }

    .line {
      display: flex;
      justify-content: space-between;
      font-size: 13.5px;
      gap: 10px;
    }

    .line-key {
      color: var(--ink2);
    }

    .line-value {
      font-weight: 600;
      white-space: nowrap;
      color: var(--ink);
    }

    .temps {
      display: grid;
      grid-template-columns: 1fr 1fr 1fr;
      gap: 10px;
    }

    .temp-value {
      font-size: 22px;
      color: var(--ink);
    }

    .aside {
      max-width: 320px;
      font-size: 13px;
      color: var(--ink2);
      line-height: 1.6;
      padding-top: 6px;
    }

    .aside p {
      margin: 8px 0 0;
    }

    /* On an actual phone, drop the 390 x 844 mockup and let the tiles use the whole screen. */
    @media (max-width: 720px) {
      .frame {
        width: 100%;
        height: auto;
        border: none;
        border-radius: 0;
        background: transparent;
        box-shadow: none;
        overflow: visible;
      }

      .status-bar,
      .aside {
        display: none;
      }

      .scroll {
        overflow: visible;
        padding: 0;
      }
    }
  `,
})
export class PhoneScreen {
  private readonly state = inject(StateService);

  protected readonly clock = computed(() =>
    new Intl.DateTimeFormat('en-US', {
      timeZone: 'America/Denver',
      hour: 'numeric',
      minute: '2-digit',
      hour12: true,
    }).format(new Date(this.state.now())),
  );

  // Not truncated: a source going offline sorts after the standing alarms, and slicing the list is how
  // that disappears from the one screen someone checks from bed.
  protected readonly alerts = computed(() =>
    deriveAlerts(this.state.state(), (key) => this.state.status(key), this.state.now()),
  );

  protected readonly victronStale = computed(() => !this.state.isLive(SOURCE.victron));

  protected readonly battery = computed(() => {
    const b = this.state.state()?.battery;
    const stale = !this.state.isLive(SOURCE.victron);
    return {
      soc: num(b?.soc, 1),
      bar: barWidth(b?.soc),
      state: b?.state ?? EMPTY,
      tone: stale ? 'stale' : b?.state === 'Charging' ? 'ok' : (b?.soc ?? 100) <= 20 ? 'warn' : 'calm',
      volts: volts(b?.voltage, 2),
      amps: signedAmps(b?.current),
      watts: watts(b?.power),
    };
  });

  protected readonly generator = computed(() => {
    const g = this.state.state()?.generator;
    const stale = !this.state.isLive(SOURCE.victron);
    return {
      state: (g?.state ?? EMPTY).toLowerCase(),
      tone: stale
        ? 'stale'
        : g?.state === 'Error'
          ? 'alarm'
          : g?.state === 'Running'
            ? 'ok'
            : g?.state === 'Stopped'
              ? 'dim'
              : 'warn',
      pulse: g?.state === 'Running',
      because:
        g?.state === 'Stopped'
          ? `Auto-start armed at ${num(g.autoStartSoc, 0)} % SOC`
          : `Running because: ${g?.runningBy ?? 'Manual'}`,
    };
  });

  protected readonly power = computed(() => {
    const state = this.state.state();
    return {
      solar: watts(state?.pv?.power),
      input: watts(state?.acInput?.connected ? state.acInput.power : 0),
      inputLabel: state?.acInput?.connected ? state.acInput.source : 'No input',
      acLoads: watts(state?.acLoads?.power),
      dc: watts(state?.dcSystem?.power),
    };
  });

  protected readonly freeze = computed(() => {
    const state = this.state.state();
    const circ = state?.circulate;
    const tank = state?.tankHeat;
    const fuel = state?.fuelPump;
    const stage = circ?.activeStage ?? null;
    const threshold = circ?.stages[0]?.thresholdF ?? null;

    return [
      {
        k: 'Outside',
        v: this.state.isLive(SOURCE.circulate) ? `${temp(circ?.tempF)} °F` : EMPTY,
        tone: threshold !== null && (circ?.tempF ?? 99) <= threshold ? 'warn' : 'calm',
      },
      {
        k: 'Circulation',
        v: !this.state.isLive(SOURCE.circulate) ? 'Unknown' : stage === null ? 'None — warm' : `Stage ${stage}`,
        tone: stage === null ? 'calm' : 'warn',
      },
      {
        k: 'Tank heaters',
        v: !this.state.isLive(SOURCE.tankHeat) ? 'Unknown' : tank?.relayOn ? 'On' : 'Off',
        tone: tank?.relayOn ? 'warn' : 'calm',
      },
      {
        k: 'Aux fuel',
        v: fuel ? `${num(fuel.levelPct, 1)} %` : EMPTY,
        tone: fuel?.failsafe ? 'alarm' : 'calm',
      },
    ];
  });

  protected readonly keyTemps = computed(() => {
    const sensors = this.state.state()?.temperatures ?? [];
    return ['Cabin', 'Outside', 'Fridge'].map((name) => {
      const sensor = sensors.find((s) => s.name === name);
      return {
        name,
        temp: sensor?.reporting ? temp(sensor.tempF) : EMPTY,
        tone: !sensor?.reporting ? 'stale' : (sensor.tempF ?? 99) <= 34 ? 'warn' : 'calm',
      };
    });
  });
}
