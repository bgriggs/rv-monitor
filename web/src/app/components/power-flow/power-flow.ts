import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { EMPTY, amps, num, volts, watts } from '../../core/format';
import { SOURCE } from '../../core/models';
import { StateService } from '../../core/state.service';

/** Anything under this is noise rather than flow, and should not animate a connector. */
const FLOWING_W = 5;

interface Leg {
  color: string;
  animation: string;
}

@Component({
  selector: 'app-power-flow',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flow">
      <!-- row 1: input source → inverter → AC loads -->
      <div class="node src" [class]="'tone-' + input().tone" [class.tint]="input().tone !== 'dim'">
        <div class="label">{{ input().label }}</div>
        <div class="value mono tone-fg">{{ input().watts }}<span class="unit"> W</span></div>
        <div class="sub">{{ input().sub }}</div>
      </div>
      <div class="connector h">
        <div class="line" [style.--line-color]="legIn().color" [style.animation]="legIn().animation"></div>
      </div>
      <div class="node inverter">
        <div class="label">{{ inverter().product }}</div>
        <div class="inverter-state">{{ inverter().state }}</div>
        <div class="sub">Mode: {{ inverter().mode }}</div>
      </div>
      <div class="connector h">
        <div class="line" [style.--line-color]="legOut().color" [style.animation]="legOut().animation"></div>
      </div>
      <div class="node loads">
        <div class="label">AC loads</div>
        <div class="value mono">{{ acLoads().watts }}<span class="unit"> W</span></div>
        <div class="sub">L1 {{ acLoads().l1 }} W · L2 {{ acLoads().l2 }} W</div>
        @if (acLoads().l2Unpowered) {
          <div class="warn-note">L2 unpowered</div>
        }
      </div>

      <!-- row 2: inverter down to the DC bus -->
      <div class="spacer r2c1"></div>
      <div class="spacer r2c2"></div>
      <div class="bus-drop">
        <div class="vline" [style.--line-color]="legBus().color" [style.animation]="legBus().animation"></div>
      </div>
      <div class="spacer r2c4"></div>
      <div class="spacer r2c5"></div>

      <!-- row 3: battery — bus — PV, with the DC system hanging below the junction -->
      <div class="node batt" [class]="'tone-' + battery().tone" [class.tint]="battery().tone !== 'dim'">
        <div class="batt-head">
          <span class="label">Battery {{ battery().direction }}</span>
          <span class="mono soc tone-fg">{{ battery().soc }}%</span>
        </div>
        <div class="value mono tone-fg">{{ battery().watts }}<span class="unit"> W</span></div>
        <div class="sub">{{ battery().sub }}</div>
      </div>
      <div class="connector h">
        <div class="line" [style.--line-color]="legBatt().color" [style.animation]="legBatt().animation"></div>
      </div>
      <div class="junction">
        <div class="vline top" [style.--line-color]="legBus().color" [style.animation]="legBus().animation"></div>
        <div class="hline" [style.--line-color]="legPv().color" [style.animation]="legPv().animation"></div>
        <div class="dot" [style.background]="legBus().color"></div>
        <div class="vline drop" [style.--line-color]="legDc().color" [style.animation]="legDc().animation"></div>
        <div class="dc-box">
          <span class="label">DC system</span>
          <span class="mono dc-w">{{ dc().watts }} W</span>
          <span class="mono dc-a muted">{{ dc().amps }} A</span>
        </div>
      </div>
      <div class="connector h">
        <div class="line" [style.--line-color]="legPv().color" [style.animation]="legPv().animation"></div>
      </div>
      <div class="node pv" [class]="'tone-' + pv().tone" [class.tint]="pv().tone !== 'dim'">
        <div class="label">PV charger</div>
        <div class="value mono tone-fg">{{ pv().watts }}<span class="unit"> W</span></div>
        @for (bank of pv().banks; track bank.name) {
          <div class="bank">
            <span class="bank-name">{{ bank.name }}</span>
            <span class="mono">{{ bank.watts }} W</span>
          </div>
        }
      </div>
    </div>
  `,
  styles: `
    .flow {
      flex: 1;
      display: grid;
      grid-template-columns: minmax(0, 1fr) 30px minmax(0, 1fr) 30px minmax(0, 1fr);
      grid-template-rows: auto 26px auto;
      align-items: stretch;
    }

    .node {
      border: 1px solid var(--line);
      background: var(--panel2);
      border-radius: 11px;
      padding: 10px 11px;
      min-width: 0;
    }

    .node.tint {
      border-color: var(--tone);
    }

    .label {
      font-size: 11px;
      color: var(--ink3);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .value {
      font-size: 26px;
      line-height: 1.2;
      color: var(--ink);
    }

    .unit {
      font-size: 12px;
      color: var(--ink3);
    }

    .sub {
      font-size: 11.5px;
      color: var(--ink3);
      margin-top: 2px;
    }

    .warn-note {
      margin-top: 5px;
      font-size: 11.5px;
      font-weight: 600;
      color: var(--warn);
    }

    .inverter {
      text-align: center;
      display: flex;
      flex-direction: column;
      justify-content: center;
      gap: 2px;
      padding: 11px;
    }

    .inverter-state {
      font-size: 17px;
      font-weight: 600;
      color: var(--ink);
    }

    .batt-head {
      display: flex;
      align-items: baseline;
      justify-content: space-between;
      gap: 8px;
    }

    .soc {
      font-size: 13px;
    }

    .bank {
      display: flex;
      justify-content: space-between;
      gap: 8px;
      font-size: 11.5px;
      color: var(--ink3);
      margin-top: 2px;
    }

    .bank-name {
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    /* Connectors: 2px dashed, animated in the direction power is actually moving. */
    .connector.h {
      display: flex;
      align-items: center;
    }

    .line {
      width: 100%;
      height: 2px;
      background: repeating-linear-gradient(
        90deg,
        var(--line-color, var(--line)) 0 8px,
        transparent 8px 14px
      );
      background-size: 14px 2px;
    }

    .vline {
      position: absolute;
      left: 50%;
      width: 2px;
      margin-left: -1px;
      background: repeating-linear-gradient(
        180deg,
        var(--line-color, var(--line)) 0 8px,
        transparent 8px 14px
      );
      background-size: 2px 14px;
    }

    .bus-drop {
      grid-column: 3;
      grid-row: 2;
      position: relative;
    }

    .bus-drop .vline {
      top: 0;
      bottom: 0;
    }

    .junction {
      grid-column: 3;
      grid-row: 3;
      position: relative;
      min-width: 0;
    }

    .junction .vline.top {
      top: 0;
      height: 50%;
    }

    .junction .hline {
      position: absolute;
      top: 50%;
      left: 0;
      right: 0;
      height: 2px;
      margin-top: -1px;
      background: repeating-linear-gradient(
        90deg,
        var(--line-color, var(--line)) 0 8px,
        transparent 8px 14px
      );
      background-size: 14px 2px;
    }

    .junction .dot {
      position: absolute;
      top: 50%;
      left: 50%;
      width: 7px;
      height: 7px;
      margin: -4px 0 0 -3.5px;
      border-radius: 50%;
    }

    .junction .vline.drop {
      top: 50%;
      margin-top: 3px;
      height: 13px;
    }

    .dc-box {
      position: absolute;
      top: 50%;
      margin-top: 16px;
      left: 0;
      right: 0;
      border: 1px solid var(--line);
      background: var(--panel2);
      border-radius: 9px;
      padding: 5px 9px;
      display: flex;
      align-items: center;
      justify-content: center;
      gap: 9px;
      white-space: nowrap;
      overflow: hidden;
    }

    .dc-w {
      font-size: 14px;
      color: var(--ink);
    }

    .dc-a {
      font-size: 12px;
    }

    .r2c1 {
      grid-column: 1;
      grid-row: 2;
    }
    .r2c2 {
      grid-column: 2;
      grid-row: 2;
    }
    .r2c4 {
      grid-column: 4;
      grid-row: 2;
    }
    .r2c5 {
      grid-column: 5;
      grid-row: 2;
    }
  `,
})
export class PowerFlow {
  private readonly state = inject(StateService);

  private readonly live = computed(() => this.state.isLive(SOURCE.victron));

  /** A flowing leg is drawn in its tone and animated; an idle one is a flat line. */
  private leg(flowing: boolean, animation: string, tone = 'var(--ok)'): Leg {
    if (!flowing || !this.live()) {
      return { color: 'var(--line)', animation: 'none' };
    }
    return { color: tone, animation: `${animation} 1.5s linear infinite` };
  }

  protected readonly input = computed(() => {
    const input = this.state.state()?.acInput;
    const connected = input?.connected ?? false;
    return {
      label: connected ? (input?.source ?? 'AC input') : 'No input — inverting',
      watts: watts(connected ? input?.power : 0),
      sub:
        input?.frequency === null || input?.frequency === undefined
          ? `limit ${input?.currentLimitA === null || input?.currentLimitA === undefined ? EMPTY : num(input.currentLimitA, 0)} A`
          : `${num(input.frequency, 1)} Hz · limit ${num(input.currentLimitA, 0)} A`,
      tone: !this.live() ? 'stale' : connected ? 'ok' : 'dim',
    };
  });

  protected readonly inverter = computed(() => {
    const inv = this.state.state()?.inverter;
    return {
      product: inv?.product ?? 'Inverter/charger',
      state: inv?.state ?? EMPTY,
      mode: inv?.mode ?? EMPTY,
    };
  });

  protected readonly acLoads = computed(() => {
    const loads = this.state.state()?.acLoads;
    return {
      watts: watts(loads?.power),
      l1: watts(loads?.l1?.power),
      l2: watts(loads?.l2?.power),
      l2Unpowered: !(this.state.state()?.acInput?.connected ?? false),
    };
  });

  protected readonly battery = computed(() => {
    const b = this.state.state()?.battery;
    const current = b?.current ?? 0;
    const charging = current > 0.5;
    const discharging = current < -0.5;
    return {
      soc: num(b?.soc, 1),
      watts: watts(b?.power),
      sub: `${volts(b?.voltage, 2)} V · ${amps(b?.current)} A`,
      direction: charging ? 'charging' : discharging ? 'discharging' : 'idle',
      tone: !this.live() ? 'stale' : (b?.soc ?? 100) <= 20 ? 'warn' : charging ? 'ok' : 'dim',
    };
  });

  protected readonly pv = computed(() => {
    const pv = this.state.state()?.pv;
    return {
      watts: watts(pv?.power),
      banks: (pv?.chargers ?? []).map((c) => ({ name: c.name, watts: watts(c.power) })),
      tone: !this.live() ? 'stale' : (pv?.power ?? 0) > FLOWING_W ? 'ok' : 'dim',
    };
  });

  protected readonly dc = computed(() => {
    const dc = this.state.state()?.dcSystem;
    return { watts: watts(dc?.power), amps: amps(dc?.current) };
  });

  // Direction follows real power: inward from the source and PV, out to the AC loads, and down or up the
  // bus depending on whether the battery is charging.
  protected readonly legIn = computed(() =>
    this.leg((this.state.state()?.acInput?.connected ?? false) && (this.state.state()?.acInput?.power ?? 0) > FLOWING_W, 'flowR'),
  );

  protected readonly legOut = computed(() => this.leg((this.state.state()?.acLoads?.power ?? 0) > FLOWING_W, 'flowR'));

  protected readonly legBus = computed(() => {
    const current = this.state.state()?.battery?.current ?? 0;
    if (current > 0.5) {
      return this.leg(true, 'flowD');
    }
    if (current < -0.5) {
      return this.leg(true, 'flowU');
    }
    return this.leg(false, 'none');
  });

  protected readonly legBatt = computed(() => {
    const current = this.state.state()?.battery?.current ?? 0;
    // The battery sits left of the bus: charging moves left, discharging moves right.
    if (current > 0.5) {
      return this.leg(true, 'flow');
    }
    if (current < -0.5) {
      return this.leg(true, 'flowR');
    }
    return this.leg(false, 'none');
  });

  protected readonly legPv = computed(() => this.leg((this.state.state()?.pv?.power ?? 0) > FLOWING_W, 'flow'));

  protected readonly legDc = computed(() => this.leg((this.state.state()?.dcSystem?.power ?? 0) > FLOWING_W, 'flowD'));
}
