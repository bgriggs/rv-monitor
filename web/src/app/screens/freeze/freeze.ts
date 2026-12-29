import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ControlsService } from '../../core/controls.service';
import { DialogService } from '../../core/dialog.service';
import { EMPTY, atDateTime, atTime, num, relative, temp } from '../../core/format';
import { SOURCE, tankNotReading } from '../../core/models';
import { StateService } from '../../core/state.service';

@Component({
  selector: 'app-freeze',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="columns">
      <!-- Water line circulation -->
      <section class="card">
        <div class="head">
          <span class="eyebrow">Water line circulation</span>
          <span class="badge tone-fg" [class]="'tone-' + circ().stageTone" [style.border-color]="'var(--tone)'">
            {{ circ().stage }}
          </span>
        </div>

        <div class="reading-row">
          <div>
            <div class="label">{{ circ().sensorLabel }}</div>
            <div class="big reading" [class]="'tone-' + circ().tempTone" [class.tone-fg]="true">
              {{ circ().temp }}<span class="unit">°F</span>
            </div>
          </div>
          <div class="beside">last read {{ circ().read }}<br />valve {{ circ().valve }}</div>
        </div>

        <div class="pair">
          <div class="inset">
            <div class="label">Last circulation</div>
            <div class="pair-value">{{ circ().last }}</div>
          </div>
          <div class="inset">
            <div class="label">Next circulation</div>
            <div class="pair-value">{{ circ().next }}</div>
          </div>
        </div>

        @if (circ().error; as error) {
          <div class="block tone-warn">
            <span class="block-body"><b class="tone-fg">Last error</b> · {{ error }}</span>
          </div>
        }

        @if (circStaleBanner(); as banner) {
          <div class="banner-stale">{{ banner }}</div>
        }

        <div class="section">
          <div class="head">
            <span class="section-title">Stages</span>
            @if (!editingCirc()) {
              <button
                type="button"
                class="btn-small"
                [disabled]="!circLive() || !circ().stages.length"
                (click)="startCircEdit()"
              >
                Edit settings
              </button>
            }
          </div>

          @if (!editingCirc()) {
            <div class="stages">
              @for (stage of circ().stages; track stage.name) {
                <div class="inset stage" [class]="'tone-' + stage.tone" [class.tint]="stage.active">
                  <div>
                    <div class="stage-name tone-fg">{{ stage.name }}</div>
                    <div class="stage-detail">{{ stage.detail }}</div>
                  </div>
                  @if (stage.active) {
                    <span class="stage-tag tone-fg">ACTIVE</span>
                  }
                </div>
              } @empty {
                <p class="note">The controller has not published its stage settings yet.</p>
              }
            </div>
          } @else {
            <div class="form">
              @for (field of circFields(); track field.key) {
                <div class="field">
                  <label [for]="field.key">{{ field.label }}</label>
                  <input
                    [id]="field.key"
                    type="text"
                    class="mono"
                    [class.invalid]="field.invalid"
                    [value]="field.value"
                    (input)="setCircField(field.key, $event)"
                  />
                  <span class="field-unit">{{ field.unit }}</span>
                </div>
              }
              @if (circError(); as error) {
                <div class="form-error">{{ error }}</div>
              }
              <div class="form-actions">
                <button
                  type="button"
                  class="btn btn-primary grow"
                  [disabled]="!circLive() || !!circError()"
                  (click)="saveCirc()"
                >
                  Save settings…
                </button>
                <button type="button" class="btn btn-quiet" (click)="cancelCircEdit()">Cancel</button>
              </div>
              <div class="note">
                Whole numbers only. Stage 2 must be colder than Stage 1. Stages can't be added or removed.
              </div>
            </div>
          }
        </div>
      </section>

      <!-- Tank heaters -->
      <section class="card">
        <div class="head">
          <span class="eyebrow">Tank heaters</span>
          <span class="badge tone-fg" [class]="'tone-' + tank().tone" [style.border-color]="'var(--tone)'">
            {{ tank().state }}
          </span>
        </div>

        <div class="reading-row">
          <div>
            <div class="label">{{ tank().sensorLabel }}</div>
            <div class="big reading" [class]="'tone-' + tank().tempTone" [class.tone-fg]="true">
              {{ tank().temp }}<span class="unit">°F</span>
            </div>
          </div>
          <div class="beside">changed {{ tank().changed }}<br />{{ tank().thresholds }}</div>
        </div>

        <div class="inset thirty">
          <span class="thirty-label">Heater on-time, last 30 days</span>
          <span class="mono thirty-value">{{ tank().thirtyDays }}</span>
        </div>

        @if (tank().fallback; as fallback) {
          <div class="block" [class]="'tone-' + fallback.tone">
            <span class="block-body"><b class="tone-fg">{{ fallback.title }}</b> · {{ fallback.body }}</span>
          </div>
        }

        @if (tankStaleBanner(); as banner) {
          <div class="banner-stale">{{ banner }}</div>
        }

        <div class="section">
          <div class="head">
            <span class="section-title">Override</span>
            <button type="button" class="btn-small" [disabled]="!tankLive()" (click)="override()">
              {{ tank().held ? 'Change or end…' : 'Hold on or off…' }}
            </button>
          </div>
          @if (tank().held; as held) {
            <div class="block" [class]="'tone-' + held.tone">
              <span class="block-body"><b class="tone-fg">{{ held.title }}</b> · {{ held.body }}</span>
            </div>
          } @else {
            <p class="note">
              Following the thresholds. An override holds the heaters on or off for up to 8 hours, whatever the
              thresholds say, and then hands back by itself.
            </p>
          }
        </div>

        <div class="section">
          <div class="head">
            <span class="section-title">Thresholds</span>
            @if (!editingTank()) {
              <button type="button" class="btn-small" [disabled]="!tankLive()" (click)="startTankEdit()">
                Edit settings
              </button>
            }
          </div>

          @if (editingTank()) {
            <div class="form">
              @for (field of tankFields(); track field.key) {
                <div class="field">
                  <label [for]="field.key">{{ field.label }}</label>
                  <input
                    [id]="field.key"
                    type="text"
                    class="mono"
                    [class.invalid]="field.invalid"
                    [value]="field.value"
                    (input)="setTankField(field.key, $event)"
                  />
                  <span class="field-unit">°F</span>
                </div>
              }
              @if (tankError(); as error) {
                <div class="form-error">{{ error }}</div>
              }
              <div class="form-actions">
                <button
                  type="button"
                  class="btn btn-primary grow"
                  [disabled]="!tankLive() || !!tankError()"
                  (click)="saveTank()"
                >
                  Save thresholds…
                </button>
                <button type="button" class="btn btn-quiet" (click)="cancelTankEdit()">Cancel</button>
              </div>
              <div class="note">Saving switches the heaters off for a moment while the controller restarts.</div>
            </div>
          }
        </div>

        <div class="section">
          <div class="section-title">Recent events</div>
          <div class="events">
            @for (event of tank().events; track event.key) {
              <div class="event">
                <span class="mono event-time">{{ event.time }}</span>
                <span class="event-what" [class]="event.on ? 'tone-warn tone-fg' : ''">{{ event.what }}</span>
                <span class="mono event-temp">{{ event.temp }}</span>
              </div>
            } @empty {
              <p class="note">No relay changes recorded yet.</p>
            }
          </div>
          @if (tank().eventsNote; as note) {
            <div class="note events-note">{{ note }}</div>
          }
        </div>
      </section>
    </div>
  `,
  styles: `
    .columns {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(430px, 1fr));
      gap: 14px;
      max-width: 1500px;
      align-items: start;
    }

    .card {
      padding: 18px;
      gap: 13px;
    }

    .label {
      font-size: 11px;
      color: var(--ink3);
    }

    .reading-row {
      display: flex;
      gap: 22px;
      align-items: flex-end;
    }

    .reading {
      font-size: 44px;
    }

    .unit {
      font-size: 15px;
      color: var(--ink3);
    }

    .beside {
      font-size: 12.5px;
      color: var(--ink2);
      padding-bottom: 6px;
      line-height: 1.55;
    }

    .pair {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 11px;
    }

    .pair-value {
      font-size: 14.5px;
      color: var(--ink);
      margin-top: 3px;
    }

    .block-body {
      font-size: 12.5px;
      color: var(--ink);
    }

    .section {
      border-top: 1px solid var(--line);
      padding-top: 13px;
      display: flex;
      flex-direction: column;
      gap: 11px;
    }

    .section-title {
      font-size: 13px;
      font-weight: 600;
    }

    .stages {
      display: flex;
      flex-direction: column;
      gap: 9px;
    }

    .stage {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 10px;
      border-radius: 10px;
    }

    .stage-name {
      font-size: 13px;
      font-weight: 600;
    }

    .stage-detail {
      font-size: 12.5px;
      color: var(--ink2);
      margin-top: 3px;
    }

    .stage-tag {
      flex: none;
      font-size: 11.5px;
      letter-spacing: 0.08em;
    }

    .thirty {
      display: flex;
      justify-content: space-between;
      align-items: baseline;
      border-radius: 10px;
    }

    .thirty-label {
      font-size: 12.5px;
      color: var(--ink2);
    }

    .thirty-value {
      font-size: 16px;
      color: var(--ink);
    }

    .events {
      display: flex;
      flex-direction: column;
    }

    .event {
      display: flex;
      align-items: baseline;
      gap: 12px;
      padding: 6px 0;
      border-bottom: 1px solid var(--line);
      font-size: 12.5px;
    }

    .event-time {
      color: var(--ink3);
      flex: none;
    }

    .event-what {
      flex: 1;
      font-weight: 600;
      color: var(--ink2);
    }

    .event-temp {
      color: var(--ink2);
    }

    .events-note {
      margin-top: 7px;
    }

    .form {
      display: flex;
      flex-direction: column;
      gap: 11px;
    }

    .field {
      display: flex;
      align-items: center;
      gap: 10px;
    }

    .field label {
      flex: 1;
      font-size: 12.5px;
      color: var(--ink2);
    }

    .field input {
      width: 86px;
      padding: 8px 10px;
      border-radius: 8px;
      border: 1px solid var(--line);
      background: var(--panel2);
      color: var(--ink);
      font-size: 14px;
      text-align: right;
    }

    .field input.invalid {
      border-color: var(--alarm);
    }

    .field-unit {
      width: 34px;
      font-size: 12px;
      color: var(--ink3);
    }

    .form-error {
      font-size: 12.5px;
      color: var(--alarm);
      line-height: 1.5;
    }

    .form-actions {
      display: flex;
      gap: 9px;
    }

    .grow {
      flex: 1;
    }
  `,
})
export class FreezeScreen {
  private readonly state = inject(StateService);
  private readonly dialogs = inject(DialogService);
  private readonly controls = inject(ControlsService);

  protected readonly circLive = computed(() => this.state.isLive(SOURCE.circulate));
  protected readonly tankLive = computed(() => this.state.isLive(SOURCE.tankHeat));

  protected readonly editingCirc = signal(false);
  protected readonly editingTank = signal(false);
  private readonly circDraft = signal<Record<string, string> | null>(null);
  private readonly tankDraft = signal<Record<string, string> | null>(null);

  private static readonly circFieldDefs: { key: string; label: string; unit: string }[] = [
    { key: 's1th', label: 'Stage 1 · threshold', unit: '°F' },
    { key: 's1int', label: 'Stage 1 · interval', unit: 'min' },
    { key: 's1dur', label: 'Stage 1 · duration', unit: 's' },
    { key: 's2th', label: 'Stage 2 · threshold', unit: '°F' },
    { key: 's2int', label: 'Stage 2 · interval', unit: 'min' },
    { key: 's2dur', label: 'Stage 2 · duration', unit: 's' },
  ];

  protected readonly circFields = computed(() => {
    const draft = this.circDraft();
    if (!draft) {
      return [];
    }
    return FreezeScreen.circFieldDefs.map((def) => ({
      ...def,
      value: draft[def.key] ?? '',
      invalid: !/^\d+$/.test((draft[def.key] ?? '').trim()),
    }));
  });

  protected readonly circError = computed(() => {
    const draft = this.circDraft();
    if (!draft) {
      return null;
    }
    if (this.circFields().some((field) => field.invalid)) {
      return 'Whole numbers only — check the highlighted fields.';
    }
    // The controller rejects this too, but saying so here saves a round trip.
    if (Number(draft['s2th']) >= Number(draft['s1th'])) {
      return 'Stage 2 must be colder than Stage 1.';
    }
    return null;
  });

  protected readonly tankFields = computed(() => {
    const draft = this.tankDraft();
    if (!draft) {
      return [];
    }
    return [
      { key: 'on', label: 'Turn heaters on at or below', value: draft['on'] ?? '', invalid: !isNumber(draft['on']) },
      { key: 'off', label: 'Turn heaters off above', value: draft['off'] ?? '', invalid: !isNumber(draft['off']) },
    ];
  });

  protected readonly tankError = computed(() => {
    const draft = this.tankDraft();
    if (!draft) {
      return null;
    }
    if (this.tankFields().some((field) => field.invalid)) {
      return 'Use numbers, for example 34 and 34.5.';
    }
    if (Number(draft['off']) <= Number(draft['on'])) {
      return 'The off threshold must be above the on threshold.';
    }
    return null;
  });

  protected startCircEdit(): void {
    const stages = this.state.state()?.circulate?.stages ?? [];
    if (stages.length < 2) {
      return;
    }
    this.circDraft.set({
      s1th: String(stages[0].thresholdF),
      s1int: String(stages[0].everyMins),
      s1dur: String(stages[0].durationSecs),
      s2th: String(stages[1].thresholdF),
      s2int: String(stages[1].everyMins),
      s2dur: String(stages[1].durationSecs),
    });
    this.editingCirc.set(true);
  }

  protected cancelCircEdit(): void {
    this.editingCirc.set(false);
    this.circDraft.set(null);
  }

  protected setCircField(key: string, event: Event): void {
    const draft = this.circDraft();
    if (draft) {
      this.circDraft.set({ ...draft, [key]: (event.target as HTMLInputElement).value });
    }
  }

  protected saveCirc(): void {
    const draft = this.circDraft();
    if (!draft || this.circError()) {
      return;
    }

    this.dialogs.open({
      title: 'Save circulation settings?',
      message:
        `Stage 1 circulates at or below ${draft['s1th']} °F, every ${draft['s1int']} min for `
        + `${draft['s1dur']} s. Stage 2 at or below ${draft['s2th']} °F, every ${draft['s2int']} min for `
        + `${draft['s2dur']} s. The controller applies them at its next check.`,
      cta: 'Save settings',
      tone: 'ok',
      pendingLabel: 'Sending to the circulation controller…',
      run: async () => {
        const outcome = await this.state.send('/api/circulate/config', {
          Stage1: {
            TempThresholdF: Number(draft['s1th']),
            CirculateFrequencyMins: Number(draft['s1int']),
            CirculateDurationSecs: Number(draft['s1dur']),
          },
          Stage2: {
            TempThresholdF: Number(draft['s2th']),
            CirculateFrequencyMins: Number(draft['s2int']),
            CirculateDurationSecs: Number(draft['s2dur']),
          },
        });
        if (outcome.ok) {
          this.cancelCircEdit();
        }
        return outcome;
      },
    });
  }

  protected startTankEdit(): void {
    const tank = this.state.state()?.tankHeat;
    this.tankDraft.set({
      on: tank?.onBelowF === null || tank?.onBelowF === undefined ? '' : String(tank.onBelowF),
      off: tank?.offAboveF === null || tank?.offAboveF === undefined ? '' : String(tank.offAboveF),
    });
    this.editingTank.set(true);
  }

  protected cancelTankEdit(): void {
    this.editingTank.set(false);
    this.tankDraft.set(null);
  }

  protected setTankField(key: string, event: Event): void {
    const draft = this.tankDraft();
    if (draft) {
      this.tankDraft.set({ ...draft, [key]: (event.target as HTMLInputElement).value });
    }
  }

  protected saveTank(): void {
    const draft = this.tankDraft();
    if (!draft || this.tankError()) {
      return;
    }

    this.dialogs.open({
      title: 'Save tank heater thresholds?',
      message:
        `Heaters come on at or below ${draft['on']} °F and go off above ${draft['off']} °F. Saving `
        + 'restarts the controller, which switches the heaters off for a moment before it picks up again.',
      cta: 'Save thresholds',
      tone: 'ok',
      pendingLabel: 'Sending to the tank heater controller…',
      run: async () => {
        const outcome = await this.state.send('/api/tank-heat/config', {
          TempThresholdDegF: Number(draft['on']),
          TempThresholdOffDegF: Number(draft['off']),
        });
        if (outcome.ok) {
          this.cancelTankEdit();
        }
        return outcome;
      },
    });
  }

  protected override(): void {
    this.controls.setTankOverride();
  }

  protected readonly circStaleBanner = computed(() => this.banner(SOURCE.circulate, 'circulation controller'));
  protected readonly tankStaleBanner = computed(() => this.banner(SOURCE.tankHeat, 'tank heater controller'));

  protected readonly circ = computed(() => {
    const c = this.state.state()?.circulate;
    const stale = !this.state.isLive(SOURCE.circulate);
    const offline = this.state.status(SOURCE.circulate) === 'offline';
    const stage = c?.activeStage ?? null;
    const threshold = c?.stages[0]?.thresholdF ?? null;
    const now = this.state.now();

    return {
      sensorLabel: c?.sensorName ? `${c.sensorName} sensor` : 'Outside sensor',
      temp: stale ? EMPTY : temp(c?.tempF),
      tempTone: stale ? 'stale' : threshold !== null && (c?.tempF ?? 99) <= threshold ? 'warn' : 'calm',
      read: stale ? 'unknown' : relative(c?.tempReadAt, now),
      valve: stale ? 'unknown' : c?.valveOpen ? 'open' : 'closed',
      stage: stale
        ? offline
          ? 'Controller offline'
          : 'Controller stale'
        : stage === null
          ? 'None — warm'
          : `Stage ${stage} active`,
      stageTone: stale ? 'stale' : stage === null ? 'calm' : 'warn',
      last: stale
        ? 'unknown'
        : c?.lastCirculationAt
          ? `${relative(c.lastCirculationAt, now)} · ${c.lastCirculationDurationSecs ?? EMPTY} s`
          : 'not since it warmed up',
      next: stale ? 'unknown' : c?.nextCirculationAt ? relative(c.nextCirculationAt, now) : EMPTY,
      error: c?.lastError ?? null,
      stages: (c?.stages ?? []).map((s, index) => ({
        name: s.name,
        detail: `at or below ${s.thresholdF} °F · every ${s.everyMins} min · for ${s.durationSecs} s`,
        active: stage === index + 1,
        tone: stage === index + 1 ? 'warn' : 'calm',
      })),
    };
  });

  protected readonly tank = computed(() => {
    const t = this.state.state()?.tankHeat;
    const stale = !this.state.isLive(SOURCE.tankHeat);
    const on = t?.relayOn ?? false;
    const now = this.state.now();
    const held = t?.override ?? null;

    // Which sensor the controller is acting on decides whether there is a reading — never a missing tempF. It acts
    // on the Outside sensor by design; the Tanks sensor only stands in when that stops.
    const standIn = t?.temperatureSource === 'tanks';
    const noReading = tankNotReading(t);

    return {
      // Named from the source, not from sensorName: that one is found by matching temperatures, and picks the
      // wrong sensor whenever two of them read alike.
      sensorLabel: standIn
        ? 'Tanks sensor, standing in'
        : noReading
          ? 'No sensor reading'
          : 'Outside sensor',
      temp: stale ? EMPTY : temp(t?.tempF),
      tempTone: stale ? 'stale' : noReading || (t?.tempF ?? 99) <= (t?.onBelowF ?? 34) ? 'warn' : 'calm',
      fallback: standIn
        ? {
            tone: stale ? 'stale' : 'warn',
            title: 'Outside sensor not reading',
            body:
              'The controller is acting on the Tanks sensor instead, against the same thresholds'
              + (t?.temperatureReadAt ? `, read ${relative(t.temperatureReadAt, now)}` : '')
              + '. The bay usually runs warmer than outside, so the heaters come on later than usual.',
          }
        : noReading
          ? {
              tone: stale ? 'stale' : 'warn',
              title: 'Tank temperature unknown',
              // Normally the controller holds the heat on with no reading; a reading the server judged stuck is
              // the exception, so this goes by what the relay is actually doing.
              body: t?.relayOn
                ? 'Neither the Tanks nor the Outside sensor has a current reading, so the controller holds the '
                  + 'heaters on until one returns. An override cannot hold them off meanwhile.'
                : 'Neither the Tanks nor the Outside sensor has a current reading, and the heaters are off. Check '
                  + 'the tank bay and the controller.',
            }
          : null,
      // relayOn is nullable on purpose: "not reported" is not "off".
      state: stale || t?.relayOn === null || t?.relayOn === undefined
        ? 'Unknown'
        : held
          ? `Held ${held.mode}`
          : on
            ? 'Heaters on'
            : 'Heaters off',
      held: held
        ? {
            tone: stale ? 'stale' : 'warn',
            title: `Held ${held.mode} until ${atTime(held.endsAt)}`,
            body: held.mode === 'off'
              ? `The thresholds are suspended until then. If the ${standIn ? 'Tanks' : 'Outside'} sensor falls to 33 °F the override ends there `
                + 'and the thresholds take over again.'
              : 'The heaters stay on whatever the thresholds say, and go back to them at that time.',
          }
        : null,
      // Held off reads as a warning like everywhere else, whatever the relay happens to be doing.
      tone: stale || t?.relayOn === null || t?.relayOn === undefined
        ? 'stale'
        : on || held?.mode === 'off'
          ? 'warn'
          : 'calm',
      changed: t?.relayChangedAt ? relative(t.relayChangedAt, now) : EMPTY,
      thresholds:
        t?.onBelowF === null || t?.onBelowF === undefined
          ? 'thresholds not reported'
          : `on ≤ ${num(t.onBelowF, 0)} °F · off > ${num(t.offAboveF, 1)} °F`,
      thirtyDays:
        t?.onHours30d === null || t?.onHours30d === undefined
          ? EMPTY
          : `${num(t.onHours30d, 1)} h (${num(t.onPercent30d, 1)} %)`,
      events: (t?.recentEvents ?? []).slice(0, 12).map((event, index) => ({
        // Two events can share a timestamp, and a duplicate track key stops the list rendering.
        key: `${event.at}-${index}`,
        time: atDateTime(event.at),
        what: event.isOn ? 'Heaters on' : 'Heaters off',
        on: event.isOn,
        temp: event.tempF === null ? EMPTY : `${temp(event.tempF)} °F`,
      })),
      eventsNote: (t?.recentEvents.length ?? 0) > 0 ? `Last ${Math.min(t!.recentEvents.length, 12)} of up to 100 stored events.` : null,
    };
  });

  private banner(key: string, what: string): string | null {
    const status = this.state.status(key);
    if (status === 'online') {
      return null;
    }
    return status === 'offline'
      ? `The ${what} is offline — the values above are the last it sent.`
      : `The ${what} is stale — no report for over 150 s.`;
  }
}

/** The tank controller takes one decimal, which is how its half-degree off threshold is expressed. */
function isNumber(raw: string | undefined): boolean {
  return /^\d+(\.\d+)?$/.test((raw ?? '').trim());
}
