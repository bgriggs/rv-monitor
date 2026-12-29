import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { deriveAlerts } from '../../core/alerts';
import { ControlsService } from '../../core/controls.service';
import { EMPTY, barWidth, gallons, hm, ms, num, signedAmps, temp, volts, watts } from '../../core/format';
import { SOURCE, tankNotReading } from '../../core/models';
import { StateService } from '../../core/state.service';

/**
 * The wall panel: one screen, no navigation, nothing to scroll, sized for the tablet mounted by the door
 * in landscape (1280 x 800 CSS px on a Galaxy Tab A9+ at stock density).
 *
 * It is not a smaller Overview. A panel is read from across the coach and tapped on the way past, so it
 * carries only what someone standing in front of it would act on, at sizes that survive being read at
 * arm's length, with every target over 48 px. Controls go through the same confirmation flow as the
 * desktop screens — a wall panel is the easiest thing in the RV to lean against.
 *
 * `?focus=<area>` rings one card. The backend loads that when an alarm wakes the tablet, so whoever gets
 * up at 2 am is looking at the thing that woke them rather than hunting for it.
 */
@Component({
  selector: 'app-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="panel" [class.stale-values]="!connected()">
      <header class="topbar">
        <div class="brand">
          <span class="name">Boondock</span>
          <span class="dot" [class]="'tone-' + feed().tone" [class.pulse]="feed().pulse"></span>
          <span class="feed" [class]="'tone-' + feed().tone">{{ feed().label }}</span>
        </div>
        <div class="mono clock">{{ clock() }}</div>
      </header>

      @if (alerts().length) {
        <div class="alerts nobar">
          @for (alert of visibleAlerts(); track alert.key) {
            <div class="alert tint" [class]="'tone-' + alert.tone">
              <span class="dot lg" [class.pulse]="alert.tone === 'alarm'"></span>
              <span class="alert-label tone-fg">{{ alert.label }}</span>
              <span class="alert-detail">{{ alert.detail }}</span>
            </div>
          }
          @if (hiddenAlerts()) {
            <div class="alert alert-count tint tone-dim">
              <span class="alert-label">+{{ hiddenAlerts() }} more</span>
            </div>
          }
        </div>
      }

      <div class="metrics">
        <div class="metric">
          <span class="eyebrow">Battery</span>
          <div class="reading">
            <span class="mono value" [class]="'tone-' + battery().tone" [class.tone-fg]="battery().tone !== 'calm'">
              {{ battery().soc }}
            </span>
            <span class="unit">%</span>
          </div>
          <div class="bar">
            <div class="bar-fill" [class]="'tone-' + battery().tone" [style.width]="battery().bar"></div>
          </div>
          <div class="mono sub">{{ battery().volts }} V · {{ battery().amps }} A</div>
          <div class="sub">{{ battery().detail }}</div>
        </div>

        <div class="metric">
          <span class="eyebrow">Solar</span>
          <div class="reading">
            <span class="mono value" [class]="'tone-' + solar().tone" [class.tone-fg]="solar().tone !== 'calm'">
              {{ solar().watts }}
            </span>
            <span class="unit">W</span>
          </div>
          <div class="sub">{{ solar().detail }}</div>
        </div>

        <div class="metric">
          <span class="eyebrow">Loads</span>
          <div class="reading">
            <span class="mono value" [class]="'tone-' + loads().tone" [class.tone-fg]="loads().tone !== 'calm'">
              {{ loads().watts }}
            </span>
            <span class="unit">W</span>
          </div>
          <div class="sub">{{ loads().detail }}</div>
        </div>

        <div class="metric">
          <span class="eyebrow">{{ input().label }}</span>
          <div class="reading">
            <span class="mono value" [class]="'tone-' + input().tone" [class.tone-fg]="input().tone !== 'calm'">
              {{ input().value }}
            </span>
            <span class="unit">{{ input().unit }}</span>
          </div>
          <div class="sub">{{ input().detail }}</div>
        </div>
      </div>

      <div class="cards">
        <!-- Held off, the tanks have lost their thresholds' protection, so the whole card says so. -->
        <section
          class="card"
          [class.ring]="focus() === 'freeze'"
          [style.border-color]="freeze().heldOff ? 'var(--warn)' : null"
        >
          <div class="card-head">
            <span class="eyebrow">Freeze protection</span>
            <span class="badge tone-fg" [class]="'tone-' + freeze().tone">{{ freeze().status }}</span>
          </div>
          <div class="pair">
            <!-- The reading the tank heaters act on: the Outside sensor's, or dashed, like any reading standing in
                 for the real one, the Tanks sensor's. -->
            <div class="cell" [class.estimated]="freeze().tankStandIn">
              <span class="cell-label">
                {{ freeze().tankLabel }}
                @if (freeze().tankNote) {
                  <span class="cell-note tone-fg" [class]="'tone-' + freeze().tankNoteTone">{{ freeze().tankNote }}</span>
                }
              </span>
              <span
                class="mono cell-value"
                [class]="'tone-' + freeze().tankTone"
                [class.tone-fg]="freeze().tankTone !== 'calm'"
              >
                {{ freeze().tankTemp }}°
              </span>
            </div>
            <div class="cell">
              <span class="cell-label">Water line</span>
              <span
                class="mono cell-value"
                [class]="'tone-' + freeze().lineTone"
                [class.tone-fg]="freeze().lineTone !== 'calm'"
              >
                {{ freeze().line }}°
              </span>
            </div>
          </div>
          <div class="rows">
            <div class="row"><span>Tank heater</span><span class="v">{{ freeze().relay }}</span></div>
            <!-- An override suspends the thresholds, so while one stands its end takes their place. -->
            <div class="row">
              <span>{{ freeze().ruleLabel }}</span>
              <span class="v" [class]="'tone-' + freeze().ruleTone" [class.tone-fg]="freeze().ruleTone !== 'calm'">
                {{ freeze().rule }}
              </span>
            </div>
            <div class="row"><span>Valve</span><span class="v">{{ freeze().valve }}</span></div>
            <div class="row"><span>Next circulation</span><span class="v">{{ freeze().next }}</span></div>
          </div>
          <div class="actions">
            <button
              type="button"
              class="tap"
              [class]="freeze().overrideClass"
              [disabled]="!tankLive()"
              (click)="act('tankOverride')"
            >
              {{ freeze().overrideCta }}
            </button>
          </div>
        </section>

        <section class="card" [class.ring]="focus() === 'heater'">
          <div class="card-head">
            <span class="eyebrow">Diesel heater</span>
            <span class="badge tone-fg" [class]="'tone-' + heater().tone">{{ heater().activity }}</span>
          </div>
          <div class="pair">
            <div class="cell">
              <span class="cell-label">Cabin</span>
              <span
                class="mono cell-value"
                [class]="'tone-' + heater().cabinTone"
                [class.tone-fg]="heater().cabinTone !== 'calm'"
              >
                {{ heater().cabin }}°
              </span>
            </div>
            <button
              type="button"
              class="cell cell-edit"
              [disabled]="!heaterLive()"
              (click)="act('minimum')"
            >
              <span class="cell-label">Minimum<span class="cell-note">tap</span></span>
              <span class="mono cell-value">{{ heater().minimum }}°</span>
            </button>
          </div>
          <div class="rows">
            <!-- Tapping what the heater is doing is how to change it: User Control, through the manager. -->
            <div class="row">
              <span>Heater</span>
              <button type="button" class="v row-edit" [disabled]="!heater().canControl" (click)="act('heater')">
                {{ heater().runState }}
              </button>
            </div>
            <div class="row">
              <span>{{ heater().sinceLabel }}</span>
              <span class="v" [class]="'tone-' + heater().sinceTone" [class.tone-fg]="heater().sinceTone !== 'calm'">
                {{ heater().since }}
              </span>
            </div>
            <div class="row">
              <span>Wake at</span>
              <button type="button" class="v row-edit" [disabled]="!heaterLive()" (click)="act('wakeTime')">
                {{ heater().wakeTime }}
              </button>
            </div>
            <div class="row">
              <span>Wake to</span>
              <button type="button" class="v row-edit" [disabled]="!heaterLive()" (click)="act('wakeTemp')">
                {{ heater().wakeTemp }}
              </button>
            </div>
            @if (heater().hasPlan) {
              <div class="row"><span>Warm to target by</span><span class="v">{{ heater().next }}</span></div>
            }
          </div>
          <div class="actions">
            @if (heater().canRelease) {
              <button type="button" class="tap tap-tone tone-ok" (click)="act('release')">Release Override</button>
            }
            @if (heater().canClearLockout) {
              <button type="button" class="tap tap-tone tone-alarm" (click)="act('clearLockout')">Clear Lockout</button>
            }
            @if (heater().canEndHold) {
              <button type="button" class="tap" (click)="act('endHold')">End Hold</button>
            }
            <button type="button" class="tap tap-quiet" [disabled]="!heaterLive()" (click)="act('away')">
              {{ heater().awayCta }}
            </button>
          </div>
        </section>

        <section class="card" [class.ring]="focus() === 'fuel'">
          <div class="card-head">
            <span class="eyebrow">Aux tank</span>
            <span class="badge tone-fg" [class]="'tone-' + pump().tone">{{ pump().state }}</span>
          </div>
          <div class="pair">
            <div class="cell" [class.estimated]="pump().gallonsEstimated">
              <span class="cell-label">
                Fuel
                @if (pump().gallonsNote) {
                  <span class="cell-note">{{ pump().gallonsNote }}</span>
                }
              </span>
              <span class="mono cell-value" [class]="'tone-' + pump().gallonsTone">
                {{ pump().gallons }}<span class="cell-unit">gal</span>
              </span>
            </div>
            <div class="cell">
              <span class="cell-label">Sender</span>
              <span
                class="mono cell-value"
                [class]="'tone-' + pump().levelTone"
                [class.tone-fg]="pump().levelTone !== 'calm'"
              >
                {{ pump().level }}<span class="cell-unit">%</span>
              </span>
            </div>
          </div>
          <div class="bar">
            <div class="bar-fill" [class]="'tone-' + pump().levelTone" [style.width]="pump().bar"></div>
          </div>
          <div class="rows">
            <div class="row"><span>{{ pump().detailLabel }}</span><span class="v">{{ pump().detail }}</span></div>
          </div>
          <div class="rows">
            <div class="row"><span>Transfer pump</span><span class="v">{{ pump().transfer }}</span></div>
          </div>
        </section>

        <section class="card">
          <div class="card-head">
            <span class="eyebrow">Generator</span>
            <span class="badge tone-fg" [class]="'tone-' + generator().tone">{{ generator().state }}</span>
          </div>
          <div class="pair">
            <div class="cell">
              <span class="cell-label">This run</span>
              <span class="mono cell-value">{{ generator().runtime }}</span>
            </div>
            <div class="cell">
              <span class="cell-label">Today</span>
              <span class="mono cell-value">{{ generator().today }}</span>
            </div>
          </div>
          <div class="rows">
            <div class="row">
              <span>Auto start/stop</span>
              <span class="v" [class]="'tone-' + generator().autoTone" [class.tone-fg]="true">
                {{ generator().auto }}
              </span>
            </div>
            <div class="row"><span>Starts below</span><span class="v">{{ generator().startSoc }}</span></div>
            <div class="row"><span>Stops at</span><span class="v">{{ generator().stopSoc }}</span></div>
            <div class="row"><span>Quiet hours</span><span class="v">{{ generator().quiet }}</span></div>
            <div class="row"><span>Total hours</span><span class="v">{{ generator().totalHours }}</span></div>
          </div>
          <div class="actions">
            @if (generator().canStop) {
              <button type="button" class="tap tap-tone tone-alarm" (click)="act('genStop')">Stop</button>
            } @else {
              <button
                type="button"
                class="tap tap-tone tone-ok"
                [disabled]="!generator().canStart"
                (click)="act('genStart')"
              >
                Start
              </button>
            }
          </div>
        </section>
      </div>

      <footer class="foot">
        <div class="temps">
          @for (sensor of temps(); track sensor.id) {
            <div class="chip">
              <span class="chip-name">{{ sensor.name }}</span>
              <span
                class="mono chip-temp"
                [class]="'tone-' + sensor.tone"
                [class.tone-fg]="sensor.tone !== 'calm'"
              >
                {{ sensor.temp }}°
              </span>
            </div>
          }
          @if (!temps().length) {
            <div class="chip"><span class="chip-name">No sensors reporting</span></div>
          }
        </div>

      </footer>
    </div>
  `,
  styles: `
    /* A wall panel is never scrolled and never zoomed: it fills the tablet exactly, and anything that
       would not fit has to come out of the design instead. */
    :host {
      display: block;
      height: 100dvh;
      overflow: hidden;
      /* Long-press selection and the blue tap flash both read as faults on a panel nobody types on. */
      user-select: none;
      -webkit-tap-highlight-color: transparent;
    }

    .panel {
      height: 100%;
      display: flex;
      flex-direction: column;
      gap: 10px;
      padding: 12px 14px;
      background: var(--bg);
    }

    .topbar {
      flex: none;
      display: flex;
      align-items: center;
      gap: 14px;
    }

    .brand {
      display: flex;
      align-items: center;
      gap: 10px;
    }

    .name {
      font-size: 22px;
      font-weight: 600;
      letter-spacing: -0.01em;
    }

    .feed {
      font-size: 14px;
    }

    .clock {
      margin-left: auto;
      font-size: 30px;
      font-weight: 500;
      letter-spacing: -0.02em;
    }

    .alerts {
      flex: none;
      display: flex;
      gap: 8px;
      overflow-x: auto;
    }

    .alert {
      flex: 0 1 auto;
      min-width: 0;
      display: flex;
      align-items: center;
      gap: 10px;
      padding: 9px 16px;
      border-radius: 999px;
      font-size: 16px;
      white-space: nowrap;
    }

    .alert-count {
      flex: none;
    }

    .alert-label {
      flex: none;
      font-weight: 600;
    }

    .alert-detail {
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      color: var(--ink2);
    }

    .metrics {
      flex: none;
      display: grid;
      grid-template-columns: repeat(4, 1fr);
      gap: 10px;
    }

    .metric,
    .card,
    .temps {
      border: 1px solid var(--line);
      border-radius: 12px;
      background: var(--panel);
      box-shadow: var(--shadow);
    }

    .metric {
      display: flex;
      flex-direction: column;
      gap: 5px;
      padding: 12px 14px;
    }

    .reading {
      display: flex;
      align-items: baseline;
      gap: 6px;
    }

    .value {
      font-size: 40px;
      font-weight: 500;
      line-height: 1;
      letter-spacing: -0.02em;
    }

    .unit {
      font-size: 16px;
      color: var(--ink2);
    }

    .sub {
      font-size: 13px;
      color: var(--ink2);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .bar {
      height: 7px;
      border-radius: 999px;
      background: var(--panel2);
      overflow: hidden;
    }

    .bar-fill {
      height: 100%;
      background: currentColor;
    }

    .cards {
      flex: 1;
      min-height: 0;
      display: grid;
      grid-template-columns: repeat(4, 1fr);
      gap: 10px;
    }

    .card {
      display: flex;
      flex-direction: column;
      gap: 10px;
      min-height: 0;
      padding: 13px 15px;
    }

    /* What the backend rings when an alarm wakes the tablet. */
    .ring {
      border-color: var(--alarm);
      box-shadow: 0 0 0 2px color-mix(in oklab, var(--alarm) 45%, transparent);
    }

    .card-head {
      display: flex;
      align-items: center;
      gap: 10px;
    }

    .card-head .eyebrow {
      font-size: 13px;
    }

    .card-head .badge {
      margin-left: auto;
      font-size: 14px;
      padding: 4px 11px;
      border-radius: 999px;
    }

    .pair {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 10px;
    }

    .cell {
      display: flex;
      flex-direction: column;
      gap: 2px;
      padding: 9px 11px;
      border-radius: 10px;
      background: var(--panel2);
    }

    .cell-label {
      display: flex;
      align-items: baseline;
      gap: 6px;
      font-size: 12px;
      color: var(--ink2);
      text-transform: uppercase;
      letter-spacing: 0.05em;
    }

    /* Opens a setting. Same face as the read-only cells so the card stays calm, with a dashed edge and
       a "tap" hint to say it does something. */
    .cell-edit,
    .row-edit {
      border: 1px dashed var(--line);
      color: inherit;
      font: inherit;
      font-variant-numeric: tabular-nums;
    }

    .cell-edit {
      text-align: left;
      min-height: 62px;
    }

    /* Scoped under .rows to outrank the global value rule's nowrap: "ventilate starting · level 4" is wider
       than a card, and wrapping it inside the 48 px target costs no height where running past the edge would. */
    .rows .row-edit {
      min-height: 48px;
      padding: 2px 12px;
      border-radius: 8px;
      background: transparent;
      white-space: normal;
    }

    .cell-note {
      color: var(--ink3);
      letter-spacing: 0.03em;
      text-transform: none;
    }

    /* The dashed edge the Diesel heater screen already uses for a reading the Fuel Calibration had to
       extrapolate, so the same number does not read as measured here and estimated there. */
    .cell.estimated {
      border: 1px dashed var(--line);
    }

    .cell-value {
      font-size: 27px;
      font-weight: 500;
      line-height: 1.05;
      letter-spacing: -0.02em;
    }

    .cell-unit {
      font-size: 14px;
      color: var(--ink2);
      margin-left: 4px;
    }

    .rows {
      display: flex;
      flex-direction: column;
      gap: 1px;
      font-size: 13px;
    }

    .row {
      display: flex;
      align-items: baseline;
      gap: 10px;
      padding: 4px 0;
      color: var(--ink2);
      border-bottom: 1px solid color-mix(in oklab, var(--line) 55%, transparent);
    }

    .row:last-child {
      border-bottom: none;
    }

    .row > .v {
      margin-left: auto;
      color: var(--ink);
      text-align: right;
    }

    .actions {
      margin-top: auto;
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
    }

    /* 52 px: past the 48 px guideline, because this gets pressed with a thumb, in the dark, by someone
       holding a coffee. */
    .tap {
      flex: 1;
      min-width: 92px;
      min-height: 52px;
      padding: 0 14px;
      border-radius: 11px;
      border: 1px solid var(--line);
      background: var(--panel2);
      color: var(--ink);
      font-size: 15px;
      font-weight: 500;
    }

    /* A tap in its status tone: Release in ok, Clear Lockout and Stop in alarm, an override standing in
       warn. One rule for all of them, colored by whichever tone-* class the button carries. */
    .tap-tone {
      border-color: var(--tone);
      background: color-mix(in oklab, var(--tone) 16%, var(--panel));
      color: var(--tone);
    }

    .tap-quiet {
      background: transparent;
      color: var(--ink2);
    }

    .tap:disabled,
    .cell-edit:disabled,
    .row-edit:disabled {
      opacity: 0.4;
    }

    .foot {
      flex: none;
      display: flex;
    }

    .temps {
      flex: 1;
      min-width: 0;
      display: flex;
      align-items: center;
      flex-wrap: wrap;
      gap: 6px;
      padding: 8px 10px;
    }

    .chip {
      flex: none;
      display: flex;
      align-items: baseline;
      gap: 6px;
      padding: 5px 10px;
      border-radius: 999px;
      background: var(--panel2);
    }

    .chip-name {
      font-size: 12px;
      color: var(--ink2);
    }

    .chip-temp {
      font-size: 16px;
      font-weight: 500;
    }

  `,
})
export class PanelScreen {
  private readonly state = inject(StateService);
  private readonly controls = inject(ControlsService);

  /**
   * Read once from the URL the backend loaded, then dropped on the first tap: the ring answers "why did
   * this wake me", and once someone is standing there it has done its job.
   */
  private readonly focused = signal(inject(ActivatedRoute).snapshot.queryParamMap.get('focus'));

  protected readonly focus = this.focused.asReadonly();
  protected readonly connected = this.state.connected;
  protected readonly heaterLive = computed(() => this.state.isLive(SOURCE.dieselHeater));
  protected readonly tankLive = computed(() => this.state.isLive(SOURCE.tankHeat));

  protected readonly clock = computed(() => this.mountainTime(new Date(this.state.now())));

  protected readonly feed = computed(() => {
    if (!this.state.connected()) {
      return { label: 'feed lost — reconnecting', tone: 'stale', pulse: true };
    }
    const count = this.state.sources().filter((source) => this.state.status(source.key) !== 'online').length;
    return count
      ? { label: `${count} source${count === 1 ? '' : 's'} not reporting`, tone: 'warn', pulse: false }
      : { label: 'all sources live', tone: 'ok', pulse: false };
  });

  protected readonly alerts = computed(() => {
    if (!this.state.connected()) {
      return [
        {
          key: 'feed',
          label: 'Dashboard feed lost',
          detail: 'nothing on screen is live',
          tone: 'stale',
          area: 'health',
        },
      ];
    }

    return deriveAlerts(this.state.state(), (key) => this.state.status(key), this.state.now());
  });

  /**
   * Three pills fit across 1280 px. deriveAlerts already orders them alarms first, so what a full strip
   * drops is the sensor-battery chatter that belongs on the Temperatures screen — but the count still
   * says something was dropped, because a panel that silently hides an alarm is worse than no panel.
   */
  protected readonly visibleAlerts = computed(() => this.alerts().slice(0, 3));

  protected readonly hiddenAlerts = computed(() => Math.max(0, this.alerts().length - 3));

  protected readonly battery = computed(() => {
    const b = this.state.state()?.battery;
    const stale = !this.state.isLive(SOURCE.victron);
    const toGo = b?.timeToGoSecs;
    return {
      soc: num(b?.soc, 1),
      bar: barWidth(b?.soc),
      tone: stale ? 'stale' : b?.state === 'Charging' ? 'ok' : (b?.soc ?? 100) <= 20 ? 'warn' : 'calm',
      volts: volts(b?.voltage, 1),
      amps: signedAmps(b?.current),
      detail:
        b?.state === 'Charging'
          ? 'charging'
          : toGo !== null && toGo !== undefined
            ? `${hm(toGo)} left`
            : (b?.state ?? EMPTY).toLowerCase(),
    };
  });

  protected readonly solar = computed(() => {
    const pv = this.state.state()?.pv;
    const stale = !this.state.isLive(SOURCE.victron);
    // Only chargers that actually reported a yield count. Coalescing an unreported one to zero would
    // put a hard "0.00 kWh today" on the wall for a number nothing has sent.
    const reported = pv?.chargers.filter((charger) => charger.yieldTodayKwh !== null) ?? [];
    const today = reported.reduce((sum, charger) => sum + (charger.yieldTodayKwh ?? 0), 0);
    return {
      watts: watts(pv?.power),
      tone: stale ? 'stale' : 'calm',
      detail: !pv?.chargers.length
        ? 'no chargers reporting'
        : `${reported.length ? num(today, 2) : EMPTY} kWh today`,
    };
  });

  protected readonly loads = computed(() => {
    const state = this.state.state();
    const stale = !this.state.isLive(SOURCE.victron);
    return {
      watts: watts(state?.acLoads?.power),
      tone: stale ? 'stale' : 'calm',
      detail: `DC ${watts(state?.dcSystem?.power)} W`,
    };
  });

  /**
   * One tile for whatever is feeding the RV. A running generator wins the tile, because it is the one a
   * person may want to do something about — and its run time matters more than its watts.
   */
  protected readonly input = computed(() => {
    const state = this.state.state();
    const stale = !this.state.isLive(SOURCE.victron);
    const generator = state?.generator;

    if (generator?.state === 'Running') {
      return {
        label: 'Generator',
        value: hm(generator.runtimeSecs),
        unit: '',
        tone: stale ? 'stale' : 'ok',
        detail: generator.startedByAutoStart ? 'started by auto-start' : 'running',
      };
    }

    const input = state?.acInput;
    return {
      label: input?.source ?? 'Shore',
      value: input?.connected ? watts(input.power) : EMPTY,
      unit: input?.connected ? 'W' : '',
      tone: stale ? 'stale' : input?.connected ? 'calm' : 'dim',
      detail: input?.connected
        ? `${volts(input.voltage, 0)} V · limit ${num(input.currentLimitA, 0)} A`
        : 'not connected',
    };
  });

  protected readonly freeze = computed(() => {
    const state = this.state.state();
    const tank = state?.tankHeat;
    const circ = state?.circulate;
    const tankStale = !this.state.isLive(SOURCE.tankHeat);
    const circStale = !this.state.isLive(SOURCE.circulate);
    const heating = tank?.relayOn === true;
    // The override as last reported. Only a live one is allowed to recolor the card: a stale one may well
    // have ended, and a warning about nothing is how warnings stop being read.
    const held = tank?.override ?? null;
    const heldLive = tankStale ? null : held;
    // Which sensor the controller is acting on: Outside by design, with Tanks standing in when that stops. This,
    // never a missing tempF, is what says there is no reading: with neither sensor the controller holds the heat
    // on, and the projection has already dropped the last value it still publishes, so the cell reads "—" rather
    // than a number that stopped.
    const standIn = tank?.temperatureSource === 'tanks';
    const noReading = tankNotReading(tank);

    return {
      status: tankStale && circStale
        ? 'not reporting'
        : noReading && !tankStale
          ? 'no reading'
          : heldLive
            ? `held ${heldLive.mode}`
            : heating
              ? 'heating'
              : 'watching',
      tone: tankStale && circStale
        ? 'stale'
        : heldLive?.mode === 'off' || (noReading && !tankStale)
          ? 'warn'
          : heating || heldLive
            ? 'ok'
            : 'calm',
      heldOff: heldLive?.mode === 'off',
      // With no reading neither sensor is named: both have stopped, or nothing has been reported yet.
      tankLabel: standIn ? 'Tanks' : tank?.temperatureSource === 'outside' ? 'Outside' : 'Temp',
      tankTemp: temp(tank?.tempF),
      tankTone: tankStale ? 'stale' : noReading || (tank?.tempF ?? 99) <= 34 ? 'warn' : 'calm',
      tankStandIn: standIn,
      tankNote: standIn ? 'backup' : noReading ? 'not reading' : '',
      tankNoteTone: tankStale ? 'stale' : 'warn',
      line: temp(circ?.tempF),
      lineTone: circStale ? 'stale' : (circ?.tempF ?? 99) <= 34 ? 'warn' : 'calm',
      relay: tank?.relayOn === null || tank?.relayOn === undefined ? EMPTY : heating ? 'on' : 'off',
      // With no reading there is nothing for the thresholds or an override to act on, and the controller holds
      // the heat on — which is the thing to say in their place.
      ruleLabel: noReading ? 'No temperature' : held ? `Held ${held.mode} until` : 'Thresholds',
      rule: noReading
        ? heating ? 'heating anyway' : 'heaters off'
        : held
          ? this.at(held.endsAt)
          : tank?.onBelowF === null || tank?.onBelowF === undefined
            ? EMPTY
            // Short enough for a 306 px card: the longer "on below … off above …" ran past its edge.
            : `on ${temp(tank.onBelowF)}° · off ${temp(tank.offAboveF)}°`,
      ruleTone: tankStale && (held || noReading) ? 'stale' : heldLive?.mode === 'off' || noReading ? 'warn' : 'calm',
      overrideCta: held ? 'Change override…' : 'Hold heaters on or off…',
      // Plain until something is being overridden; then it wears the override's tone.
      overrideClass: heldLive ? `tap-tone tone-${heldLive.mode === 'off' ? 'warn' : 'ok'}` : '',
      // Commanded, not measured: nothing confirms flow, so the panel says only what was asked for.
      valve: circ === null || circ === undefined ? EMPTY : circ.valveOpen ? 'open' : 'closed',
      next: this.at(circ?.nextCirculationAt),
    };
  });

  protected readonly heater = computed(() => {
    const heater = this.state.state()?.dieselHeater;
    const stale = !this.state.isLive(SOURCE.dieselHeater);
    const activity = heater?.activity ?? EMPTY;
    const plan = heater?.warmUpPlan;
    const control = heater?.userControl ?? null;

    return {
      activity: stale ? 'not reporting' : activity.toLowerCase(),
      tone: stale
        ? 'stale'
        : activity === 'Fault Lockout'
          ? 'alarm'
          // Held off — or in User Control without saying which way — is heat taken away.
          : activity === 'Manual Override' || heater?.enabled === false || (activity === 'User Control' && control?.on !== true)
            ? 'warn'
            : activity === 'Warm-up' || activity === 'Hold' || control?.on
              ? 'ok'
              : 'calm',
      cabin: temp(heater?.cabin?.temperatureF),
      cabinTone: stale
        ? 'stale'
        : (heater?.cabin?.temperatureF ?? 99) <= (heater?.settings?.minimumTemperatureF ?? 40)
          ? 'warn'
          : 'calm',
      minimum: temp(heater?.settings?.minimumTemperatureF),
      // What the heater itself reports, whoever chose it: the Heat Model normally, User Control when someone
      // has asked. Tapping it asks the manager — never the heater — so the Minimum Temperature stays guarded.
      runState: heater?.heater?.reachable === false
        ? 'unreachable'
        : [(heater?.heater?.runState ?? EMPTY).toLowerCase(), heater?.heater?.heatLevel != null ? `level ${heater.heater.heatLevel}` : null]
            .filter(Boolean)
            .join(' · '),
      wakeTime: heater?.settings?.wakeTarget.time ?? EMPTY,
      wakeTemp: heater?.settings ? `${temp(heater.settings.wakeTarget.temperatureF)}°` : EMPTY,
      // During User Control, when it ends matters more than when it began.
      sinceLabel: control ? (control.on ? 'On until' : 'Held off until') : 'Since',
      since: this.at(control ? control.endsAt : heater?.activitySince),
      sinceTone: stale ? 'calm' : control?.on === false ? 'warn' : 'calm',
      // The manager refuses User Control in Fault Lockout and while disabled, so it is not offered then.
      canControl: !stale && !!heater && activity !== 'Fault Lockout' && activity !== 'Disabled',
      hasPlan: !!plan?.reachBy,
      next: this.at(plan?.reachBy),
      canRelease: !stale && activity === 'Manual Override',
      canClearLockout: !stale && activity === 'Fault Lockout',
      canEndHold: !stale && !!heater?.hold?.startedAt,
      awayCta: heater?.away ? 'Away is on' : 'Set Away',
    };
  });

  protected readonly pump = computed(() => {
    const state = this.state.state();
    const pump = state?.fuelPump;
    const fuel = state?.dieselHeater?.fuel;
    const stale = !this.state.isLive(SOURCE.fuelPump);
    const remaining =
      pump?.pumpOn && pump.manual && pump.manualRunSecs !== null && pump.manualRunLimitSecs
        ? Math.max(0, pump.manualRunLimitSecs - pump.manualRunSecs)
        : null;

    // The gallons are the heater manager's number, not the pump controller's, so they go stale on its
    // clock: an hours-old reading under a live badge is how someone sets off with an empty aux tank.
    const fuelStale = !this.state.isLive(SOURCE.dieselHeater);

    return {
      state: stale ? 'not reporting' : pump?.failsafe ? 'fail-safe' : (pump?.state ?? EMPTY).toLowerCase(),
      tone: stale ? 'stale' : pump?.failsafe ? 'alarm' : pump?.pumpOn ? 'ok' : 'calm',
      gallons: gallons(fuel?.auxTankGal),
      gallonsTone: fuelStale ? 'stale' : 'calm',
      gallonsEstimated: !fuelStale && fuel?.fuelDepthExtrapolated === true,
      gallonsNote: fuelStale ? 'stale' : fuel?.fuelDepthExtrapolated ? 'est' : '',
      level: num(pump?.levelPct, 0),
      levelTone: stale ? 'stale' : (pump?.levelPct ?? 100) <= 15 ? 'warn' : 'calm',
      bar: barWidth(pump?.levelPct),
      transfer: fuel?.transferPumpKnown === false ? 'unknown' : (fuel?.transferPumpState ?? EMPTY),
      detailLabel: remaining !== null ? 'Stops itself in' : 'State since',
      detail: remaining !== null ? ms(remaining) : this.at(pump?.stateSince),
      // The fail-safe latches until someone power-cycles the controller in the RV, so every button is
      // dead until then — offering one that cannot work is worse than offering none.
      locked: stale || pump?.failsafe === true,
    };
  });

  protected readonly generator = computed(() => {
    const generator = this.state.state()?.generator;
    const stale = !this.state.isLive(SOURCE.victron);
    return {
      state: stale ? 'unknown' : (generator?.state ?? EMPTY).toLowerCase(),
      tone: stale ? 'stale' : generator?.state === 'Error' ? 'alarm' : generator?.state === 'Running' ? 'ok' : 'calm',
      canStart: !stale && generator?.canStart === true,
      canStop: !stale && generator?.canStop === true,
      runtime: generator?.state === 'Running' ? hm(generator.runtimeSecs) : EMPTY,
      today: hm(generator?.todayRuntimeSecs),
      // Auto start is what carries the battery overnight unattended. Off is not an error, but it is
      // worth reading as a warning on a panel: nothing will start the generator for you.
      auto: stale ? EMPTY : generator?.autoStartEnabled ? 'enabled' : 'disabled',
      autoTone: stale ? 'stale' : generator?.autoStartEnabled ? 'ok' : 'warn',
      startSoc: generator?.autoStartSoc === null || generator?.autoStartSoc === undefined
        ? EMPTY
        : `${num(generator.autoStartSoc, 0)} %`,
      stopSoc: generator?.autoStopSoc === null || generator?.autoStopSoc === undefined
        ? EMPTY
        : `${num(generator.autoStopSoc, 0)} %`,
      quiet: stale ? EMPTY : generator?.quietHours ? 'yes' : 'no',
      totalHours: generator?.totalRuntimeHours === null || generator?.totalRuntimeHours === undefined
        ? EMPTY
        : `${num(generator.totalRuntimeHours, 0)} h`,
    };
  });

  protected readonly temps = computed(() =>
    (this.state.state()?.temperatures ?? []).map((sensor) => ({
      id: sensor.id,
      name: sensor.name,
      temp: sensor.reporting ? temp(sensor.tempF) : EMPTY,
      tone: !sensor.reporting ? 'stale' : (sensor.tempF ?? 99) <= 34 ? 'warn' : 'calm',
    })),
  );

  /** Every control on the panel routes through here, so the ring comes off whichever one is pressed. */
  protected act(action: string): void {
    this.focused.set(null);
    switch (action) {
      case 'minimum':
        this.controls.setMinimumTemperature();
        break;
      case 'heater':
        this.controls.setHeater();
        break;
      case 'tankOverride':
        this.controls.setTankOverride();
        break;
      case 'wakeTime':
        this.controls.editWakeTime();
        break;
      case 'wakeTemp':
        this.controls.setWakeTemperature();
        break;
      case 'release':
        this.controls.releaseOverride();
        break;
      case 'clearLockout':
        this.controls.clearLockout();
        break;
      case 'endHold':
        this.controls.endHold();
        break;
      case 'away':
        this.controls.toggleAway();
        break;
      case 'genStart':
        this.controls.startGenerator();
        break;
      case 'genStop':
        this.controls.stopGenerator();
        break;
    }
  }

  private at(iso: string | null | undefined): string {
    return iso ? this.mountainTime(new Date(iso)) : EMPTY;
  }

  private mountainTime(value: Date): string {
    return new Intl.DateTimeFormat('en-US', {
      timeZone: 'America/Denver',
      hour: 'numeric',
      minute: '2-digit',
      hour12: true,
    }).format(value);
  }
}
