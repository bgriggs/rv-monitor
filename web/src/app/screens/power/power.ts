import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { EMPTY, amps, hm, num, signedAmps, volts, watts } from '../../core/format';
import { AlarmState, PvChargerState, SOURCE } from '../../core/models';
import { StateService } from '../../core/state.service';

interface Row {
  k: string;
  v: string;
  tone?: string;
}

interface BankCard {
  id: string;
  name: string;
  stage: string;
  stageTone: string;
  power: string;
  detail: string;
  today: string;
}

@Component({
  selector: 'app-power',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (staleBanner(); as banner) {
      <div class="banner-stale screen-banner">{{ banner }}</div>
    }

    <div class="grid12" [class.stale-values]="!live()">
      <!-- Battery -->
      <section class="card span4">
        <span class="eyebrow">Battery</span>
        @if (battery(); as b) {
          <div class="soc">
            <span class="big">{{ b.soc }}</span>
            <span class="pct">%</span>
            <span class="state" [class]="'tone-' + b.stateTone">{{ b.state }}</span>
          </div>
          <div class="rows">
            @for (row of b.rows; track row.k) {
              <div class="row">
                <span>{{ row.k }}</span>
                <span class="v" [class]="row.tone ? 'tone-' + row.tone + ' tone-fg' : ''">{{ row.v }}</span>
              </div>
            }
          </div>
        } @else {
          <p class="note">No battery monitor reporting.</p>
        }
      </section>

      <!-- Solar -->
      <section class="card span5">
        <div class="head">
          <span class="eyebrow">Solar</span>
          <span class="mono total">{{ pvTotal() }} W total</span>
        </div>
        <div class="banks">
          @for (bank of banks(); track bank.id) {
            <div class="inset bank">
              <div class="head">
                <span class="bank-name">{{ bank.name }}</span>
                <span class="badge tone-fg" [class]="'tone-' + bank.stageTone" [style.border-color]="'var(--tone)'">
                  {{ bank.stage }}
                </span>
              </div>
              <div class="bank-power mono">{{ bank.power }}<span class="unit"> W</span></div>
              <div class="bank-detail">{{ bank.detail }}<br />{{ bank.today }}</div>
            </div>
          } @empty {
            <p class="note">No solar chargers reporting.</p>
          }
        </div>
        <div class="dc">
          <span>DC system loads</span>
          <span class="mono">{{ dcSystem() }}</span>
        </div>
      </section>

      <!-- Inverter -->
      <section class="card span3">
        <span class="eyebrow">Inverter / charger</span>
        @if (inverter(); as inv) {
          <div class="inverter-state">{{ inv.state }}</div>
          <div class="inverter-mode">Mode: {{ inv.mode }} · {{ inv.product }}</div>
          <div class="alarms">
            @for (alarm of inv.alarms; track alarm.key) {
              <div class="alarm" [class]="'tone-' + tone(alarm)" [class.tint]="alarm.level !== 'ok'">
                <span class="dot sm"></span>
                <span class="alarm-name">{{ alarm.name }}</span>
                <span class="alarm-status tone-fg">{{ label(alarm) }}</span>
              </div>
            } @empty {
              <p class="note">This inverter reports no alarm states.</p>
            }
          </div>
        } @else {
          <p class="note">No inverter reporting.</p>
        }
      </section>

      <!-- AC loads -->
      <section class="card span7">
        <span class="eyebrow">AC loads · split phase 120 V</span>
        <div class="legs">
          <div class="inset leg">
            <div class="head">
              <span class="leg-name">L1</span>
              <span class="leg-note tone-ok tone-fg">Inverter backed</span>
            </div>
            <div class="leg-power mono">{{ l1Power() }}<span class="unit"> W</span></div>
            <div class="leg-detail">{{ l1Detail() }}</div>
          </div>
          <div class="inset leg" [class.tint]="l2Unpowered()" [class.tone-warn]="l2Unpowered()">
            <div class="head">
              <span class="leg-name">L2</span>
              <span class="leg-note" [class.tone-fg]="l2Unpowered()">{{ l2Note() }}</span>
            </div>
            <div class="leg-power mono" [class.muted]="l2Unpowered()">{{ l2Power() }}<span class="unit"> W</span></div>
            <div class="leg-detail">{{ l2Detail() }}</div>
          </div>
        </div>
        <div class="foot-note">
          Only L1 is backed by the inverter. L2 has power only while shore or the generator is connected.
        </div>
      </section>

      <!-- Shore / generator -->
      <section class="card span5">
        <div class="head">
          <span class="eyebrow">Shore / generator input</span>
          <span class="badge tone-fg" [class]="'tone-' + inputTone()" [style.border-color]="'var(--tone)'">
            {{ connected() ? 'Connected' : 'Not connected' }}
          </span>
        </div>
        <div class="source tone-fg" [class]="'tone-' + inputTone()">{{ source() }}</div>
        <div class="rows">
          @for (row of inputRows(); track row.k) {
            <div class="row">
              <span>{{ row.k }}</span>
              <span class="v">{{ row.v }}</span>
            </div>
          }
        </div>
        <div class="foot-note">
          Shore and the generator share one input through the transfer switch, so only one can be the source.
        </div>
      </section>
    </div>
  `,
  styles: `
    .screen-banner {
      margin-bottom: 14px;
      max-width: 1760px;
    }

    .span3 {
      grid-column: span 3;
    }
    .span4 {
      grid-column: span 4;
    }
    .span5 {
      grid-column: span 5;
    }
    .span7 {
      grid-column: span 7;
    }

    /* The numbers themselves are painted violet by the global .stale-values rule; this carries the rest
       of the card's text with them. */
    .grid12.stale-values .card {
      color: var(--stale);
    }

    .soc {
      display: flex;
      align-items: flex-end;
      gap: 6px;
      line-height: 0.9;
    }

    .soc .big {
      font-size: 56px;
    }

    .soc .pct {
      font-size: 21px;
      color: var(--ink3);
    }

    .soc .state {
      font-size: 13px;
      font-weight: 600;
      color: var(--tone, var(--ink));
      margin-left: 8px;
      margin-bottom: 6px;
    }

    .total {
      font-size: 17px;
    }

    .banks {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 12px;
    }

    .bank {
      display: flex;
      flex-direction: column;
      gap: 7px;
    }

    .bank-name {
      font-size: 13px;
      font-weight: 600;
    }

    .bank-power {
      font-size: 28px;
    }

    .bank-detail {
      font-size: 12px;
      color: var(--ink2);
      line-height: 1.6;
    }

    .dc {
      border-top: 1px solid var(--line);
      padding-top: 11px;
      display: flex;
      justify-content: space-between;
      align-items: baseline;
      font-size: 13px;
      color: var(--ink2);
    }

    .dc .mono {
      font-size: 17px;
      color: var(--ink);
    }

    .inverter-state {
      font-size: 20px;
      font-weight: 600;
    }

    .inverter-mode {
      font-size: 12.5px;
      color: var(--ink2);
    }

    .alarms {
      display: flex;
      flex-direction: column;
      gap: 6px;
      margin-top: 2px;
    }

    .alarm {
      display: flex;
      align-items: center;
      gap: 9px;
      padding: 7px 10px;
      border-radius: 9px;
      border: 1px solid var(--line);
      background: var(--panel2);
      font-size: 12.5px;
    }

    .alarm .dot.sm {
      width: 6px;
      height: 6px;
      background: var(--tone, var(--ok));
    }

    .alarm-name {
      flex: 1;
      color: var(--ink);
    }

    .alarm-status {
      font-size: 12px;
      font-weight: 600;
    }

    .legs {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 12px;
    }

    .leg {
      padding: 12px;
    }

    .leg-name {
      font-size: 13px;
      font-weight: 600;
    }

    .leg-note {
      font-size: 11.5px;
      color: var(--ink2);
    }

    .leg-power {
      font-size: 30px;
      margin-top: 4px;
    }

    .leg-detail {
      font-size: 12px;
      color: var(--ink2);
      margin-top: 3px;
    }

    .foot-note {
      font-size: 12.5px;
      color: var(--ink2);
      line-height: 1.5;
      border-top: 1px solid var(--line);
      padding-top: 11px;
    }

    .source {
      font-size: 20px;
      font-weight: 600;
    }
  `,
})
export class PowerScreen {
  private readonly state = inject(StateService);

  protected readonly live = computed(() => this.state.isLive(SOURCE.victron));

  protected readonly staleBanner = computed(() => {
    const status = this.state.status(SOURCE.victron);
    if (status === 'online') {
      return null;
    }
    return status === 'offline'
      ? 'Victron system offline — nothing on this screen is live'
      : 'Victron system stale — these are the last values it sent';
  });

  protected readonly battery = computed(() => {
    const b = this.state.state()?.battery;
    if (!b) {
      return null;
    }

    const discharging = b.state === 'Discharging';
    const rows: Row[] = [
      { k: 'Voltage', v: `${volts(b.voltage, 2)} V` },
      { k: 'Current', v: `${signedAmps(b.current)} A` },
      { k: 'Power', v: `${watts(b.power)} W` },
      { k: 'Consumed', v: b.consumedAh === null ? EMPTY : `${num(b.consumedAh, 1)} Ah` },
      {
        k: 'Time remaining',
        v: discharging && b.timeToGoSecs !== null ? hm(b.timeToGoSecs) : EMPTY,
      },
      {
        k: 'Starter battery',
        v: b.starterAlarm
          ? `${volts(b.starterVoltage, 1)} V  alarm`
          : b.starterVoltage === null
            ? EMPTY
            : `${volts(b.starterVoltage, 1)} V`,
        tone: b.starterAlarm ? 'alarm' : undefined,
      },
    ];

    return {
      soc: num(b.soc, 1),
      state: b.state ?? EMPTY,
      stateTone: b.state === 'Charging' ? 'ok' : 'calm',
      rows,
    };
  });

  protected readonly pvTotal = computed(() => watts(this.state.state()?.pv?.power));

  protected readonly banks = computed<BankCard[]>(() =>
    (this.state.state()?.pv?.chargers ?? []).map((charger) => this.bank(charger)),
  );

  protected readonly dcSystem = computed(() => {
    const dc = this.state.state()?.dcSystem;
    return dc ? `${watts(dc.power)} W · ${amps(dc.current)} A` : EMPTY;
  });

  protected readonly inverter = computed(() => {
    const inv = this.state.state()?.inverter;
    return inv
      ? {
          state: inv.state ?? EMPTY,
          mode: inv.mode ?? EMPTY,
          product: inv.product ?? 'Inverter/charger',
          alarms: inv.alarms,
        }
      : null;
  });

  protected readonly l1Power = computed(() => watts(this.state.state()?.acLoads?.l1?.power));
  protected readonly l2Power = computed(() => watts(this.state.state()?.acLoads?.l2?.power));
  protected readonly l1Detail = computed(() => this.legDetail(true));
  protected readonly l2Detail = computed(() => this.legDetail(false));
  /**
   * Only asserted when the Victron system is actually reporting. With it stale we do not know whether
   * shore is connected, and "L2 unpowered" would be a claim rather than a reading.
   */
  protected readonly l2Unpowered = computed(
    () => this.live() && this.state.state()?.acInput?.connected === false,
  );

  protected readonly l2Note = computed(() => {
    if (!this.live()) {
      return 'Backed by shore or the generator';
    }
    return this.l2Unpowered() ? 'Unpowered — shore or generator only' : `Powered by ${this.source()}`;
  });

  protected readonly connected = computed(() => this.state.state()?.acInput?.connected ?? false);
  protected readonly source = computed(() => {
    const input = this.state.state()?.acInput;
    if (!input) {
      return EMPTY;
    }
    return input.connected ? input.source : 'No input — inverting';
  });
  protected readonly inputTone = computed(() => (this.connected() ? 'ok' : 'dim'));

  protected readonly inputRows = computed<Row[]>(() => {
    const input = this.state.state()?.acInput;
    if (!input) {
      return [];
    }

    return [
      { k: 'Total input', v: `${watts(input.connected ? input.power : 0)} W` },
      { k: 'L1 / L2', v: `${watts(input.l1?.power)} / ${watts(input.l2?.power)} W` },
      { k: 'Voltage', v: `${volts(input.voltage, 1)} V` },
      { k: 'Frequency', v: input.frequency === null ? EMPTY : `${num(input.frequency, 1)} Hz` },
      { k: 'Input current limit', v: input.currentLimitA === null ? EMPTY : `${num(input.currentLimitA, 0)} A` },
    ];
  });

  protected tone(alarm: AlarmState): string {
    return alarm.level === 'alarm' ? 'alarm' : alarm.level === 'warning' ? 'warn' : 'ok';
  }

  protected label(alarm: AlarmState): string {
    return alarm.level === 'alarm' ? 'Alarm' : alarm.level === 'warning' ? 'Warning' : 'OK';
  }

  private bank(charger: PvChargerState): BankCard {
    const stage = charger.stage ?? EMPTY;
    return {
      id: charger.id,
      name: charger.name,
      stage,
      stageTone: stage === 'Fault' ? 'alarm' : stage === 'Off' ? 'dim' : 'ok',
      power: watts(charger.power),
      detail: `${volts(charger.pvVoltage, 1)} V panel · ${amps(charger.current)} A out`,
      today: `Today ${num(charger.yieldTodayKwh, 1)} kWh · max ${watts(charger.maxPowerTodayW)} W`,
    };
  }

  private legDetail(first: boolean): string {
    const leg = first ? this.state.state()?.acLoads?.l1 : this.state.state()?.acLoads?.l2;
    if (!leg) {
      return EMPTY;
    }
    return `${volts(leg.voltage, 1)} V · ${amps(leg.current)} A`;
  }
}
