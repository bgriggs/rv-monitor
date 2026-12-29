import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { PowerFlow } from '../../components/power-flow/power-flow';
import { ControlsService } from '../../core/controls.service';
import { EMPTY, atDateTime, atTime, barWidth, hm, num, relative, temp, watts } from '../../core/format';
import { SOURCE, tankNotReading } from '../../core/models';
import { StateService } from '../../core/state.service';

/** Freezing, in °F: at or below this the design turns a sensor amber. */
const FREEZING = 34;

@Component({
  selector: 'app-overview',
  imports: [PowerFlow, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="overview">
      <!-- Temperatures: one non-wrapping row, dragged sideways with the mouse. -->
      <div
        #strip
        class="strip nobar"
        [style.cursor]="dragging() ? 'grabbing' : 'grab'"
        (mousedown)="startDrag($event)"
      >
        <span class="eyebrow">Temps</span>
        @for (sensor of sensors(); track sensor.id) {
          <div class="pill" [class]="'tone-' + sensor.tone" [class.tint]="sensor.tone !== 'calm'">
            <span class="dot"></span>
            <span class="pill-name">{{ sensor.name }}</span>
            <span class="mono pill-temp tone-fg">{{ sensor.temp }}</span>
          </div>
        }
        <a class="pill-btn" routerLink="/temperatures">All sensors</a>
      </div>

      <!-- Sources -->
      <div class="strip wrap">
        <span class="eyebrow">Sources</span>
        @for (source of sources(); track source.key) {
          <div class="pill" [class]="'tone-' + source.tone" [class.tint]="source.tone !== 'ok'">
            <span class="dot" [class.pulse]="source.status === 'offline'"></span>
            <span class="pill-name">{{ source.name }}</span>
            <span class="pill-status tone-fg">{{ source.label }}</span>
          </div>
        }
        <a class="pill-btn" routerLink="/health">System health</a>
      </div>

      <div class="grid12">
        <section class="card span7">
          <div class="head">
            <span class="eyebrow">Power flow</span>
            <span class="head-note">Inverter · {{ inverterState() }}</span>
          </div>
          <app-power-flow />
        </section>

        <section class="card span5 start">
          <div class="head">
            <span class="eyebrow">Diesel heater</span>
            <a class="btn-small" routerLink="/diesel-heater">Manager</a>
          </div>
          @if (heater(); as h) {
            <div class="activity">
              <span class="dot lg" [class]="'tone-' + h.tone" [class.pulse]="h.pulse"></span>
              <span class="activity-name tone-fg" [class]="'tone-' + h.tone">{{ h.activity }}</span>
              <span class="since">{{ h.since }}</span>
            </div>
            <div class="cabin-row">
              <div class="cabin">
                <div class="label">Cabin</div>
                <div class="big cabin-temp" [class]="'tone-' + h.cabinTone" [class.tone-fg]="true">
                  {{ h.cabin }}<span class="unit"> °F</span>
                </div>
                <div class="label src">{{ h.cabinSource }}</div>
              </div>
              <div class="run">
                <span class="running tone-fg" [class]="'tone-' + h.runTone">{{ h.running }}</span>
                <div class="steps">
                  @for (step of h.steps; track $index) {
                    <span class="step" [class.on]="step" [class]="'tone-' + h.runTone"></span>
                  }
                </div>
                <span class="label">{{ h.level }}</span>
              </div>
            </div>
            <div class="next">{{ h.next }}</div>
            <div class="heater-controls">
              <button type="button" class="btn small-control" [disabled]="!heaterLive()" (click)="editWakeTime()">
                Wake Target <span class="mono wake">{{ h.wakeTime }}</span>
              </button>
              <button type="button" class="btn btn-quiet small-control" [disabled]="!heaterLive()" (click)="toggleAway()">
                {{ h.awayCta }}
              </button>
            </div>
            @if (h.staleBanner) {
              <div class="banner-stale">{{ h.staleBanner }}</div>
            }
          } @else {
            <p class="note">The diesel heater manager has not reported yet.</p>
          }
        </section>

        <section class="card fuel start">
          <div class="head">
            <span class="eyebrow">Diesel heater fuel</span>
            <a class="btn-small" routerLink="/heater-fuel">Controls</a>
          </div>
          @if (fuel(); as f) {
            <div class="gauge-row">
              <div class="gauge">
                <div class="fill" [style.height]="f.bar" [style.background]="'var(--tone)'" [class]="'tone-' + f.tone"></div>
              </div>
              <div class="gauge-read">
                <div class="level">
                  <span class="mono level-value" [class]="'tone-' + f.tone" [class.tone-fg]="f.failsafe">{{ f.level }}</span>
                  <span class="level-unit">%</span>
                </div>
                <div class="fuel-state tone-fg" [class]="'tone-' + f.tone">{{ f.state }}</div>
                <div class="fuel-desc">{{ f.description }}</div>
              </div>
            </div>
            @if (f.failsafe) {
              <div class="block tone-alarm">
                Fail-safe tripped — power-cycle the controller. Pump controls disabled.
              </div>
            }
            @if (f.staleBanner) {
              <div class="banner-stale">{{ f.staleBanner }}</div>
            }
          } @else {
            <p class="note">The fuel pump controller has not reported yet.</p>
          }
        </section>

        <section class="card span5">
          <div class="head">
            <span class="eyebrow">Freeze protection</span>
            <a class="btn-small" routerLink="/freeze">Settings</a>
          </div>
          <div class="freeze">
            <div class="inset">
              <div class="label">Outside</div>
              <div class="big freeze-temp" [class]="'tone-' + freeze().outsideTone" [class.tone-fg]="true">
                {{ freeze().outside }}<span class="unit">°F</span>
              </div>
              <div class="label read">read {{ freeze().read }}</div>
            </div>
            <div class="inset col" [class]="'tone-' + freeze().stageTone" [class.tint]="freeze().stageTone !== 'calm'">
              <div class="label">Water circulation</div>
              <div class="state tone-fg">{{ freeze().stage }}</div>
              <div class="sub">{{ freeze().stageDetail }}</div>
              <div class="grow"></div>
              <div class="label">Valve {{ freeze().valve }}</div>
            </div>
            <div class="inset col" [class]="'tone-' + freeze().tankTone" [class.tint]="freeze().tankTone !== 'calm'">
              <div class="label">Tank heaters</div>
              <div class="state tone-fg">{{ freeze().tank }}</div>
              <div class="sub">{{ freeze().tankDetail }}</div>
              <div class="grow"></div>
              <div class="label">changed {{ freeze().tankChanged }}</div>
            </div>
          </div>
        </section>

        <section class="card span3">
          <div class="head">
            <span class="eyebrow">Generator</span>
            <span class="head-note">{{ generator().total }} h total</span>
          </div>
          <div class="activity">
            <span class="dot lg" [class]="'tone-' + generator().tone" [class.pulse]="generator().pulse"></span>
            <span class="activity-name tone-fg" [class]="'tone-' + generator().tone">{{ generator().state }}</span>
          </div>
          <div class="because">{{ generator().because }}</div>
          @if (generator().timer) {
            <div class="inset timer">
              <span class="label">Timer remaining</span>
              <span class="mono timer-value">{{ generator().timer }}</span>
            </div>
          }
          <div class="gen-times">
            <div>
              Run time
              <div class="mono gen-value">{{ generator().runtime }}</div>
            </div>
            <div>
              Today
              <div class="mono gen-value">{{ generator().today }}</div>
            </div>
          </div>
          <div class="grow"></div>
          <div class="gen-controls">
            @if (generator().canStart) {
              <button type="button" class="btn btn-primary grow" [disabled]="!victronLive()" (click)="startGenerator()">
                Start generator…
              </button>
            }
            @if (generator().canStop) {
              <button type="button" class="btn grow" [disabled]="!victronLive()" (click)="stopGenerator()">
                Stop generator…
              </button>
            }
            <a class="btn btn-quiet gen-link" routerLink="/generator">Details</a>
          </div>
        </section>
      </div>
    </div>
  `,
  styles: `
    .overview {
      display: flex;
      flex-direction: column;
      gap: 14px;
      max-width: 1760px;
    }

    .strip {
      display: flex;
      align-items: center;
      gap: 8px;
      flex-wrap: nowrap;
      overflow-x: auto;
      position: sticky;
      left: 0;
      width: 100%;
      user-select: none;
    }

    .strip.wrap {
      flex-wrap: wrap;
      overflow: visible;
    }

    .pill-name {
      color: var(--ink2);
    }

    .pill-temp,
    .pill-status {
      font-weight: 500;
    }

    .span3 {
      grid-column: span 3;
    }
    .span5 {
      grid-column: 1 / span 5;
    }
    .span7 {
      grid-column: span 7;
    }

    .fuel {
      grid-column: span 2;
      width: 250px;
    }

    .start {
      align-self: start;
    }

    .head-note {
      font-size: 12px;
      color: var(--ink2);
    }

    .grow {
      flex: 1;
    }

    .label {
      font-size: 11px;
      color: var(--ink3);
    }

    .activity {
      display: flex;
      align-items: center;
      gap: 10px;
    }

    .activity-name {
      font-size: 23px;
      font-weight: 600;
      letter-spacing: -0.01em;
      white-space: nowrap;
    }

    .since {
      font-size: 11.5px;
      color: var(--ink3);
      white-space: nowrap;
    }

    .cabin-row {
      display: flex;
      gap: 14px;
      align-items: flex-end;
    }

    .cabin {
      flex: 1;
      min-width: 0;
    }

    .cabin-temp {
      font-size: 38px;
    }

    .cabin .src {
      margin-top: 3px;
    }

    .run {
      flex: none;
      display: flex;
      flex-direction: column;
      gap: 6px;
      align-items: flex-end;
    }

    .running {
      font-size: 13px;
      font-weight: 600;
      white-space: nowrap;
    }

    .steps {
      display: flex;
      gap: 3px;
    }

    .step {
      width: 11px;
      height: 16px;
      border-radius: 3px;
      border: 1px solid var(--line);
      background: var(--panel2);
    }

    .step.on {
      border-color: var(--tone);
      background: var(--tone);
    }

    .next {
      border-top: 1px solid var(--line);
      padding-top: 11px;
      font-size: 12.5px;
      color: var(--ink2);
      line-height: 1.5;
    }

    .gauge-row {
      display: flex;
      gap: 14px;
      align-items: center;
      flex: 1;
    }

    .gauge {
      flex: none;
      width: 46px;
      height: 118px;
      border: 1px solid var(--line);
      border-radius: 9px;
      background: var(--panel2);
      position: relative;
      overflow: hidden;
    }

    .gauge .fill {
      position: absolute;
      left: 0;
      right: 0;
      bottom: 0;
      opacity: 0.85;
    }

    .gauge-read {
      flex: 1;
      min-width: 0;
    }

    .level {
      display: flex;
      align-items: flex-end;
      gap: 4px;
      line-height: 1;
    }

    .level-value {
      font-size: 40px;
      color: var(--ink);
    }

    .level-unit {
      font-size: 16px;
      color: var(--ink3);
    }

    .fuel-state {
      font-size: 14px;
      font-weight: 600;
      margin-top: 7px;
    }

    .fuel-desc {
      font-size: 12px;
      color: var(--ink2);
      margin-top: 4px;
      line-height: 1.45;
    }

    .freeze {
      display: grid;
      grid-template-columns: 1fr 1fr 1fr;
      gap: 11px;
      flex: 1;
    }

    .freeze .inset.col {
      display: flex;
      flex-direction: column;
    }

    .freeze-temp {
      font-size: 33px;
      line-height: 1.1;
    }

    .freeze .read {
      margin-top: 4px;
    }

    .freeze .state {
      font-size: 17px;
      font-weight: 600;
      margin-top: 3px;
    }

    .freeze .sub {
      font-size: 11.5px;
      color: var(--ink2);
      margin-top: 5px;
      line-height: 1.45;
    }

    .because {
      font-size: 12.5px;
      color: var(--ink2);
      line-height: 1.5;
    }

    .timer {
      display: flex;
      align-items: baseline;
      justify-content: space-between;
      border-radius: 10px;
    }

    .timer-value {
      font-size: 22px;
      color: var(--ink);
    }

    .gen-times {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 8px;
      font-size: 12px;
      color: var(--ink2);
    }

    .gen-value {
      font-size: 15px;
      color: var(--ink);
    }

    .gen-controls {
      display: flex;
      gap: 8px;
    }

    .gen-link {
      flex: none;
      text-align: center;
      text-decoration: none;
      padding: 11px 13px;
    }

    .heater-controls {
      display: flex;
      align-items: center;
      gap: 9px;
      flex-wrap: wrap;
    }

    .small-control {
      min-height: 38px;
      padding: 9px 13px;
      font-size: 13px;
    }

    .wake {
      font-size: 15px;
      margin-left: 4px;
    }

    .unit {
      font-size: 14px;
      color: var(--ink3);
    }
  `,
})
export class OverviewScreen {
  private readonly state = inject(StateService);
  private readonly controls = inject(ControlsService);
  private readonly strip = viewChild<ElementRef<HTMLElement>>('strip');

  protected readonly dragging = signal(false);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.endDrag());
  }

  protected readonly sensors = computed(() =>
    (this.state.state()?.temperatures ?? []).map((sensor) => ({
      id: sensor.id,
      name: sensor.name,
      temp: sensor.reporting ? `${temp(sensor.tempF)}°` : EMPTY,
      tone: !sensor.reporting
        ? 'stale'
        : sensor.tempF !== null && sensor.tempF <= FREEZING
          ? 'warn'
          : sensor.lowBattery
            ? 'warn'
            : 'calm',
    })),
  );

  protected readonly sources = computed(() =>
    this.state.sources().map((source) => {
      const status = this.state.status(source.key);
      return {
        key: source.key,
        name: source.name,
        status,
        label: status === 'online' ? 'Online' : status === 'stale' ? 'Stale' : 'Offline',
        tone: status === 'online' ? 'ok' : status === 'stale' ? 'stale' : 'alarm',
      };
    }),
  );

  protected readonly inverterState = computed(() => this.state.state()?.inverter?.state ?? EMPTY);

  protected readonly heater = computed(() => {
    const h = this.state.state()?.dieselHeater;
    if (!h) {
      return null;
    }

    const status = this.state.status(SOURCE.dieselHeater);
    const stale = status !== 'online';
    const level = h.heater?.heatLevel ?? null;
    const on = h.heater?.on ?? false;

    return {
      activity: h.activity,
      // A User Control that does not say which way is treated as the worrying way.
      tone: stale ? 'stale' : this.activityTone(h.activity, h.userControl?.on !== true),
      pulse: h.activity === 'Fault Lockout',
      since: h.activitySince ? `since ${atTime(h.activitySince)} · ${relative(h.activitySince, this.state.now())}` : '',
      cabin: temp(h.cabin?.temperatureF),
      cabinTone: stale
        ? 'stale'
        : (h.cabin?.temperatureF ?? 99) <= (h.settings?.minimumTemperatureF ?? 45) + 2
          ? 'warn'
          : 'calm',
      cabinSource:
        !h.cabin || h.cabin.source === 'unavailable'
          ? 'Cabin source unavailable'
          : `from the ${h.cabin.source} sensor`,
      running: on ? 'Running' : 'Off',
      runTone: stale ? 'stale' : on ? 'ok' : 'dim',
      steps: [1, 2, 3, 4].map((step) => on && level !== null && step <= level),
      // Never name a Heat Level the heater did not report — with it unreachable there is no level to show.
      level: level === null ? 'Heat Level —' : `Heat Level ${level}`,
      next: this.nextThing(h),
      wakeTime: h.settings?.wakeTarget.time ?? EMPTY,
      // Labeled with what pressing it does, not with the state it is in.
      awayCta: h.away ? 'Turn Away off…' : 'Turn Away on…',
      staleBanner: stale
        ? status === 'offline'
          ? 'Heater manager offline — nothing is controlling the heater. Take over in the heater’s own app.'
          : 'Heater manager stale — no status for over 150 s. Values are the last received.'
        : null,
    };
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
      failsafe: f.failsafe,
      tone: f.failsafe ? 'alarm' : stale ? 'stale' : f.state === 'Pumping' ? 'ok' : f.state.includes('retry') ? 'warn' : 'calm',
      description: this.pumpDescription(f.state),
      staleBanner: stale
        ? this.state.status(SOURCE.fuelPump) === 'offline'
          ? 'Fuel pump controller offline — this is its last reading.'
          : 'Fuel pump controller stale — no report for over 15 s.'
        : null,
    };
  });

  protected readonly freeze = computed(() => {
    const state = this.state.state();
    const circ = state?.circulate;
    const tank = state?.tankHeat;
    const circStale = !this.state.isLive(SOURCE.circulate);
    const tankStale = !this.state.isLive(SOURCE.tankHeat);
    const stage = circ?.activeStage ?? null;
    const threshold = circ?.stages[0]?.thresholdF ?? null;
    const activeStage = stage === null ? null : circ?.stages[stage - 1];

    return {
      outside: circStale ? EMPTY : temp(circ?.tempF),
      outsideTone: circStale ? 'stale' : threshold !== null && (circ?.tempF ?? 99) <= threshold ? 'warn' : 'calm',
      read: circStale ? 'unknown' : relative(circ?.tempReadAt, this.state.now()),
      stage: circStale
        ? this.state.status(SOURCE.circulate) === 'offline'
          ? 'Controller offline'
          : 'Controller stale'
        : stage === null
          ? 'None — warm'
          : `Stage ${stage} active`,
      stageTone: circStale ? 'stale' : stage === null ? 'calm' : 'warn',
      stageDetail: circStale
        ? 'No data from the circulation controller.'
        : stage === null
          ? threshold === null
            ? 'No circulation needed'
            : `Above ${threshold} °F — no circulation needed`
          : activeStage
            ? `Circulating every ${activeStage.everyMins} min for ${activeStage.durationSecs} s`
            : 'Circulating — the controller has not published this stage yet',
      valve: circStale ? 'unknown' : circ?.valveOpen ? 'open' : 'closed',
      // relayOn is nullable on purpose: "not reported" is not "off".
      tank: tankStale || tank?.relayOn === null || tank?.relayOn === undefined
        ? 'Unknown'
        : tank.override
          ? `Held ${tank.override.mode}`
          : tank.relayOn
            ? 'Heaters on'
            : 'Heaters off',
      tankTone: tankStale || tank?.relayOn === null || tank?.relayOn === undefined
        ? 'stale'
        : tank.relayOn || tank.override?.mode === 'off'
          ? 'warn'
          : 'calm',
      // During an override the thresholds are suspended, so quoting them would make a cold tank look like a fault.
      // Which sensor is being read comes from the source the controller names, never from a missing tempF: the
      // Outside sensor by design, with the Tanks sensor standing in when that stops.
      tankDetail: tankNotReading(tank)
        ? `No current temperature from either sensor — heaters ${tank?.relayOn ? 'held on' : 'off'}`
        : tank?.tempF === null || tank?.tempF === undefined
          ? 'No temperature reported'
          : `${tank.temperatureSource === 'tanks' ? 'Outside sensor out, Tanks' : 'Outside'} ${temp(tank.tempF)}°F · ${
              tank.override
                ? `held ${tank.override.mode} until ${atTime(tank.override.endsAt)}`
                : `on at or below ${num(tank.onBelowF, 0)}°F`
            }`,
      tankChanged: tank?.relayChangedAt ? relative(tank.relayChangedAt, this.state.now()) : EMPTY,
    };
  });

  protected readonly generator = computed(() => {
    const g = this.state.state()?.generator;
    const stale = !this.state.isLive(SOURCE.victron);
    if (!g) {
      return {
        state: EMPTY,
        tone: 'dim',
        pulse: false,
        because: 'No generator service reporting.',
        timer: null as string | null,
        runtime: EMPTY,
        today: EMPTY,
        total: EMPTY,
        canStart: false,
        canStop: false,
      };
    }

    return {
      state: g.state,
      tone: stale ? 'stale' : g.state === 'Error' ? 'alarm' : g.state === 'Running' ? 'ok' : g.state === 'Stopped' ? 'dim' : 'warn',
      pulse: g.state === 'Running' || g.state === 'Warming up' || g.state === 'Cooling down',
      because: this.generatorBecause(g.state, g.runningBy, g.lastStartAt, g.autoStartSoc),
      timer: g.state === 'Running' && (g.manualTimerSecs ?? 0) > 0 ? hm(g.manualTimerSecs) : null,
      runtime: g.state === 'Stopped' ? EMPTY : hm(g.runtimeSecs),
      today: hm(g.todayRuntimeSecs),
      total: num(g.totalRuntimeHours, 0),
      canStart: g.canStart,
      canStop: g.canStop,
    };
  });

  protected readonly victronLive = computed(() => this.state.isLive(SOURCE.victron));
  protected readonly heaterLive = computed(() => this.state.isLive(SOURCE.dieselHeater));

  protected startGenerator(): void {
    this.controls.startGenerator();
  }

  protected stopGenerator(): void {
    this.controls.stopGenerator();
  }

  protected editWakeTime(): void {
    this.controls.editWakeTime();
  }

  protected toggleAway(): void {
    this.controls.toggleAway();
  }

  /** Click-drag the temperature strip sideways, as the design specifies. */
  protected startDrag(event: MouseEvent): void {
    const element = this.strip()?.nativeElement;
    if (!element || element.scrollWidth <= element.clientWidth) {
      return;
    }

    event.preventDefault();
    const startX = event.clientX;
    const startScroll = element.scrollLeft;
    this.dragging.set(true);

    const move = (e: MouseEvent) => {
      element.scrollLeft = startScroll - (e.clientX - startX);
    };
    const up = () => this.endDrag();

    this.endDrag = () => {
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
      this.dragging.set(false);
      this.endDrag = () => {};
    };

    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  }

  /**
   * Detaches the drag listeners. Held as a field so navigating away mid-drag — the strip contains a link —
   * cannot leave them writing to a detached element.
   */
  private endDrag: () => void = () => {};

  private activityTone(activity: string, heldOff: boolean): string {
    switch (activity) {
      case 'Warm-up':
      case 'Hold':
        return 'ok';
      // Held off is heat taken away, so it reads as a warning; run on, it is doing what was asked.
      case 'User Control':
        return heldOff ? 'warn' : 'ok';
      case 'Manual Override':
        return 'warn';
      case 'Fault Lockout':
        return 'alarm';
      case 'Disabled':
        return 'dim';
      default:
        return 'calm';
    }
  }

  private nextThing(h: NonNullable<ReturnType<StateService['state']>>['dieselHeater']): string {
    if (!h) {
      return '';
    }
    switch (h.activity) {
      case 'Warm-up':
        return h.warmUpPlan?.reachBy
          ? `At ${num(h.warmUpPlan.targetF, 0)} °F by ${atTime(h.warmUpPlan.reachBy)}`
          : 'Running to reach the Wake Target';
      case 'Hold':
        return h.hold?.endsAt ? `Holding until ${atTime(h.hold.endsAt)}` : 'Holding the target';
      case 'Manual Override':
        return h.manualOverride?.endsAt ? `Service resumes at ${atTime(h.manualOverride.endsAt)}` : 'Service paused';
      case 'User Control':
        return h.userControl ? `Normal control resumes at ${atTime(h.userControl.endsAt)}` : 'Normal control resumes later';
      case 'Fault Lockout':
        return 'Nothing will start it until cleared';
      case 'Disabled':
        return 'Nothing is protecting the Cabin';
      default:
        return h.warmUpPlan?.startAt ? `Warm-up at ${atTime(h.warmUpPlan.startAt)}` : 'Minimum Temperature only';
    }
  }

  private pumpDescription(state: string): string {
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
        return '';
    }
  }

  private generatorBecause(
    state: string,
    runningBy: string | null,
    lastStartAt: string | null,
    autoStartSoc: number | null,
  ): string {
    if (state === 'Stopped') {
      const last = lastStartAt ? `Last started ${atDateTime(lastStartAt)}.` : 'Not started recently.';
      return autoStartSoc === null ? last : `${last} Auto-start armed at ${num(autoStartSoc, 0)} % SOC.`;
    }
    if (state === 'Error') {
      return 'Auto-start requested a run and the generator did not come up.';
    }
    return `Running because: ${runningBy ?? 'Manual'}.`;
  }
}
