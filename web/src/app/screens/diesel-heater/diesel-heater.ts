import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ControlsService } from '../../core/controls.service';
import { DialogService } from '../../core/dialog.service';
import { EMPTY, atDateTime, atTime, gallons, num, relative, temp } from '../../core/format';
import { DieselHeaterSettings, SOURCE } from '../../core/models';
import { StateService } from '../../core/state.service';

interface Field {
  key: keyof Draft;
  label: string;
  hint: string;
  value: string;
  invalid: boolean;
}

interface Draft {
  minimumTemperatureF: string;
  hysteresisF: string;
  faultRetries: string;
  wakeTime: string;
  wakeTemperatureF: string;
  holdLimitMins: string;
  warmUpMarginMins: string;
}

@Component({
  selector: 'app-diesel-heater',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (heater(); as h) {
      <div class="grid12">
        <!-- Activity -->
        <section class="card span5" [class]="'tone-' + h.tone" [class.bordered]="h.bordered">
          <span class="eyebrow">Activity</span>
          <div class="activity-row">
            <span class="dot xl" [class.pulse]="h.pulse"></span>
            <span class="activity tone-fg">{{ h.activity }}</span>
          </div>
          <div class="since">{{ h.since }}</div>
          <div class="meaning">{{ h.meaning }}</div>

          @if (staleBanner(); as banner) {
            <div class="banner-stale">{{ banner }}</div>
          }

          @if (h.hasOverride) {
            <div class="block tone-warn">
              <span class="block-title tone-fg">Nothing is protecting the Minimum Temperature</span>
              <span class="block-body">
                All control is paused until {{ h.overrideEnds }}, including Minimum Temperature protection.
                Release it to hand the heater back to the service now.
              </span>
              <button type="button" class="btn btn-warn self-start" [disabled]="!live()" (click)="release()">
                Release…
              </button>
            </div>
          }

          @if (h.userControl; as control) {
            <div class="block" [class]="'tone-' + control.tone">
              <span class="block-title tone-fg">{{ control.title }}</span>
              <span class="block-body">{{ control.body }}</span>
              <button
                type="button"
                class="btn self-start"
                [class.btn-warn]="control.tone === 'warn'"
                [disabled]="!live()"
                (click)="releaseUserControl()"
              >
                End User Control…
              </button>
            </div>
          }

          @if (h.isLockout) {
            <div class="block tone-alarm">
              <span class="block-title tone-fg">Fault Retries {{ h.retries }}</span>
              <span class="block-body">
                The heater tried and stopped itself. Nothing will start it until a person clears the
                lockout — check the heater before you do.
              </span>
              <button type="button" class="btn btn-danger self-start" [disabled]="!live()" (click)="clearLockout()">
                Clear Fault Lockout…
              </button>
            </div>
          }

          @if (h.retryLine; as retry) {
            <div class="block tone-warn"><span class="block-body">{{ retry }}</span></div>
          }

          @if (h.hasHold) {
            <div class="inset hold">
              <div class="rows">
                <div class="row"><span>Started</span><span class="v">{{ h.holdStarted }}</span></div>
                <div class="row"><span>Ends (Hold Limit {{ h.holdLimit }} min)</span><span class="v">{{ h.holdEnds }}</span></div>
              </div>
              <button type="button" class="btn self-start" [disabled]="!live()" (click)="endHold()">End Hold…</button>
            </div>
          }

          @if (h.clockBad) {
            <div class="block tone-warn">
              <span class="block-body">
                Clock not synchronized — Warm-ups and Holds are waiting. Minimum Temperature protection
                carries on regardless.
              </span>
            </div>
          }

          @if (h.lastError; as error) {
            <div class="block tone-alarm">
              <span class="block-body"><b class="tone-fg">Last command refused</b> · {{ error }}</span>
            </div>
          }

          <div class="grow"></div>
          <div class="activity-foot">
            <span>{{ h.next }}</span>
            <span class="muted">{{ h.awayLabel }}</span>
          </div>
        </section>

        <!-- Warm-up Plan + Heat Model -->
        <section class="card span4">
          <span class="eyebrow">Warm-up Plan</span>
          @if (h.plan.length) {
            <div class="rows">
              @for (row of h.plan; track row.k) {
                <div class="row"><span>{{ row.k }}</span><span class="v">{{ row.v }}</span></div>
              }
            </div>
          }
          @if (h.planUnreachable) {
            <div class="block tone-warn">
              <span class="block-body">
                Wake Target not reachable. Even starting as early as it may — 8 hours ahead — the heater
                runs at full heat and will fall short of the target.
              </span>
            </div>
          }
          @if (h.planAbsent; as absent) {
            <div class="empty">
              <span class="empty-title">No Warm-up Plan</span>
              <span class="empty-body">{{ absent }}</span>
            </div>
          }
          <div class="section">
            <span class="model-head">{{ h.modelHead }}</span>
            <span class="model-note">{{ h.modelNote }}</span>
            <div class="rows compact">
              @for (row of h.model; track row.k) {
                <div class="row"><span>{{ row.k }}</span><span class="v">{{ row.v }}</span></div>
              }
            </div>
          </div>
        </section>

        <!-- The heater itself -->
        <section class="card span3">
          <div class="head">
            <span class="eyebrow">Heater</span>
            <span class="reading-note" [class.tone-stale]="!h.reachable" [class.tone-fg]="!h.reachable">
              {{ h.readingNote }}
            </span>
          </div>
          <div class="running-row">
            <span class="running tone-fg" [class]="'tone-' + h.runTone">{{ h.running }}</span>
            <span class="run-state">{{ h.runState }}</span>
          </div>
          <div class="levels">
            <div class="steps">
              @for (step of h.steps; track $index) {
                <span class="step" [class.on]="step" [class]="'tone-' + h.runTone"></span>
              }
            </div>
            <span class="level-label">{{ h.level }}</span>
          </div>
          <div class="rows">
            <div class="row"><span>Mode</span><span class="v">{{ h.mode }}</span></div>
            <div class="row">
              <span>Fault</span>
              <span class="v" [class]="h.faulted ? 'tone-alarm tone-fg' : ''">{{ h.fault }}</span>
            </div>
            <div class="row"><span>History</span><span class="v muted">{{ h.lastFault }}</span></div>
            <div class="row"><span>Supply</span><span class="v">{{ h.volts }} V</span></div>
          </div>
          <div class="temps">
            <div><div class="label">Cabin</div><div class="mono temp-value">{{ h.cabin }}°</div></div>
            <div><div class="label">Outside</div><div class="mono temp-value">{{ h.outside }}°</div></div>
            <div><div class="label">Intake</div><div class="mono temp-value muted">{{ h.intake }}°</div></div>
            <div><div class="label">Panel</div><div class="mono temp-value muted">{{ h.panel }}°</div></div>
          </div>
        </section>

        <!-- Settings -->
        <section class="card span5">
          <div class="head">
            <span class="eyebrow">Settings</span>
            @if (!editing()) {
              <button type="button" class="btn-small" [disabled]="!live()" (click)="startEdit()">Edit settings</button>
            }
          </div>

          @if (!editing()) {
            <div class="rows">
              @for (row of h.settings; track row.k) {
                <div class="row"><span>{{ row.k }}</span><span class="v">{{ row.v }}</span></div>
              }
            </div>
          } @else {
            <div class="form">
              @for (field of fields(); track field.key) {
                <div class="field">
                  <label [for]="field.key">
                    {{ field.label }}<span class="muted"> · {{ field.hint }}</span>
                  </label>
                  <input
                    [id]="field.key"
                    type="text"
                    class="mono"
                    [class.invalid]="field.invalid"
                    [value]="field.value"
                    (input)="setField(field.key, $event)"
                  />
                </div>
              }
              @if (formError(); as error) {
                <div class="form-error">{{ error }}</div>
              }
              <div class="form-actions">
                <button
                  type="button"
                  class="btn btn-primary grow"
                  [disabled]="!live() || !!formError()"
                  (click)="saveSettings()"
                >
                  Save settings…
                </button>
                <button type="button" class="btn btn-quiet" (click)="cancelEdit()">Cancel</button>
              </div>
              <div class="note">
                Settings are all-or-nothing — a rejected edit changes nothing. The Wake Target temperature's
                floor moves with the Minimum Temperature and Hysteresis.
              </div>
            </div>
          }
        </section>

        <!-- Aux Tank & fuel -->
        <section class="card span4">
          <span class="eyebrow">Aux Tank &amp; fuel</span>
          <div class="sender-row">
            <div>
              <div class="label">Sender Level</div>
              <div class="mono sender">{{ h.sender }}<span class="unit"> %</span></div>
            </div>
            <div class="beside">raw float sender<br />Transfer Pump {{ h.transferPump }}</div>
          </div>

          @if (h.gallons; as gal) {
            <div class="inset gallons" [class.estimated]="h.gallonsEstimated">
              <div class="gallons-head">
                <span class="label">Aux Tank</span>
                <span class="mono gallons-value">{{ gal }} gal</span>
              </div>
              @if (h.gallonsEstimated) {
                <span class="estimate">
                  Estimated — the Sender Level is past the measured Fuel Calibration points, so this follows
                  their slope. The float stops falling before the Aux Tank is dry, so a low reading that has
                  stopped changing means this much <b>at most</b>. A measurement here would make it exact.
                </span>
              }
            </div>
          } @else {
            <div class="empty">
              <span class="empty-title">Aux Tank gallons not available</span>
              <span class="empty-body">{{ h.gallonsEmpty }}</span>
            </div>
          }

          <div class="rows">
            @for (row of h.fuel; track row.k) {
              <div class="row">
                @if (row.reset) {
                  <span class="key-with-action">
                    {{ row.k }}
                    <button type="button" class="btn-small" [disabled]="!live()" (click)="resetFuel()">Reset…</button>
                  </span>
                } @else {
                  <span>{{ row.k }}</span>
                }
                <span class="v">{{ row.v }}</span>
              </div>
            }
          </div>
        </section>

        <!-- Commands -->
        <section class="card span3">
          <span class="eyebrow">Commands</span>
          <button type="button" class="btn command" [disabled]="!live() || !h.canControl" (click)="runHeater()">
            {{ h.userControl ? 'Change User Control…' : 'Run the heater…' }}
          </button>
          <button type="button" class="btn command" [disabled]="!live()" (click)="toggleAway()">{{ h.awayCta }}</button>
          <button type="button" class="btn command" [disabled]="!live() || !h.canMeasure" (click)="measure()">
            Record a fuel measurement…
          </button>
          <button type="button" class="btn btn-quiet command" [disabled]="!live()" (click)="resetFuel()">
            Reset Fuel Consumed…
          </button>
          <button type="button" class="btn btn-quiet command danger" [disabled]="!live()" (click)="disableManager()">
            Turn the manager off…
          </button>
          <div class="note commands-note">
            Settings answer in about 5 seconds; commands can take up to 35, because the service may be
            mid-conversation with the heater. A command that doesn't apply fails with a message.
          </div>
        </section>

        <!-- Recent activity -->
        <section class="card span8">
          <span class="eyebrow">Recent activity</span>
          @for (event of h.events; track event.key) {
            <div class="event">
              <span class="mono event-time">{{ event.time }}</span>
              <span class="event-text" [class]="'tone-' + event.tone" [class.tone-fg]="event.tone !== 'ink2'">
                {{ event.sentence }}
              </span>
              <span class="mono event-temp">{{ event.temp }}</span>
            </div>
          } @empty {
            <p class="note">
              Nothing since the dashboard started. The manager does not retain its events, so this list
              fills as things happen.
            </p>
          }
        </section>
      </div>
    } @else {
      <section class="card">
        <span class="eyebrow">Diesel heater</span>
        <p class="note">The heater manager has not reported yet.</p>
      </section>
    }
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
    .span8 {
      grid-column: 1 / span 8;
    }

    .card {
      padding: 18px;
      gap: 13px;
      align-self: start;
    }

    .card.bordered {
      border-color: var(--tone);
    }

    .activity-row {
      display: flex;
      align-items: center;
      gap: 12px;
    }

    .activity {
      font-size: 36px;
      font-weight: 600;
      letter-spacing: -0.02em;
      line-height: 1;
    }

    .since {
      font-size: 12.5px;
      color: var(--ink3);
    }

    .meaning {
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

    .self-start {
      align-self: flex-start;
      margin-top: 4px;
      padding: 10px 14px;
      font-size: 13.5px;
    }

    .btn-warn {
      border-color: var(--warn);
      background: var(--panel);
      color: var(--warn);
    }

    .hold {
      display: flex;
      flex-direction: column;
      gap: 7px;
    }

    .grow {
      flex: 1;
    }

    .activity-foot {
      border-top: 1px solid var(--line);
      padding-top: 12px;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      flex-wrap: wrap;
      font-size: 12.5px;
      color: var(--ink2);
    }

    .empty {
      border: 1px dashed var(--line);
      border-radius: 11px;
      padding: 16px;
      display: flex;
      flex-direction: column;
      gap: 6px;
    }

    .empty-title {
      font-size: 13px;
      font-weight: 600;
      color: var(--ink2);
    }

    .empty-body {
      font-size: 12.5px;
      color: var(--ink3);
      line-height: 1.55;
    }

    .section {
      border-top: 1px solid var(--line);
      padding-top: 12px;
      display: flex;
      flex-direction: column;
      gap: 6px;
    }

    .model-head {
      font-size: 12.5px;
      color: var(--ink2);
    }

    .model-note {
      font-size: 12.5px;
      color: var(--ink3);
      line-height: 1.55;
    }

    /* Beside the label, not the value: a control between them would push this row's value out of the column */
    .key-with-action {
      display: inline-flex;
      align-items: baseline;
      gap: 8px;
    }

    .rows.compact > .row {
      padding: 3px 0;
      border-top: none;
      font-size: 12.5px;
    }

    .rows.compact > .row > .v {
      font-size: 12.5px;
    }

    .reading-note {
      font-size: 11.5px;
      color: var(--ink3);
      white-space: nowrap;
    }

    .running-row {
      display: flex;
      align-items: center;
      gap: 10px;
    }

    .running {
      font-size: 20px;
      font-weight: 600;
    }

    .run-state {
      font-size: 13px;
      color: var(--ink2);
    }

    .levels {
      display: flex;
      align-items: center;
      gap: 9px;
    }

    .steps {
      display: flex;
      gap: 3px;
    }

    .step {
      width: 13px;
      height: 19px;
      border-radius: 3px;
      border: 1px solid var(--line);
      background: var(--panel2);
    }

    .step.on {
      border-color: var(--tone);
      background: var(--tone);
    }

    .level-label {
      font-size: 12.5px;
      color: var(--ink2);
      white-space: nowrap;
    }

    .temps {
      border-top: 1px solid var(--line);
      padding-top: 12px;
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 10px;
    }

    .label {
      font-size: 11px;
      color: var(--ink3);
    }

    .temp-value {
      font-size: 20px;
      color: var(--ink);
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
      min-width: 0;
      font-size: 12.5px;
      color: var(--ink2);
    }

    .field input {
      width: 92px;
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

    .form-error {
      font-size: 12.5px;
      color: var(--alarm);
      line-height: 1.5;
    }

    .form-actions {
      display: flex;
      gap: 9px;
    }

    .sender-row {
      display: flex;
      gap: 16px;
      align-items: flex-end;
    }

    .sender {
      font-size: 36px;
      color: var(--ink);
      line-height: 1.05;
    }

    .unit {
      font-size: 14px;
      color: var(--ink3);
    }

    .beside {
      font-size: 12.5px;
      color: var(--ink3);
      padding-bottom: 5px;
      line-height: 1.55;
    }

    .gallons {
      display: flex;
      flex-direction: column;
      gap: 4px;
    }

    .gallons.estimated {
      border-style: dashed;
    }

    .gallons-head {
      display: flex;
      justify-content: space-between;
      align-items: baseline;
    }

    /* Not .reading-note: that one is nowrap, and this sentence has to wrap inside the card */
    .estimate {
      font-size: 11.5px;
      color: var(--ink3);
      line-height: 1.5;
    }

    .gallons-value {
      font-size: 20px;
      color: var(--ink);
    }

    .command {
      padding: 12px;
      border-radius: 10px;
      font-size: 13.5px;
      text-align: left;
    }

    .command.danger:hover:not(:disabled) {
      color: var(--alarm);
      border-color: var(--alarm);
    }

    .commands-note {
      border-top: 1px solid var(--line);
      padding-top: 11px;
      margin-top: 2px;
    }

    .event {
      display: flex;
      align-items: baseline;
      gap: 14px;
      padding: 7px 0;
      border-top: 1px solid var(--line);
    }

    .event-time {
      font-size: 12.5px;
      color: var(--ink3);
      flex: none;
      width: 124px;
    }

    .event-text {
      flex: 1;
      min-width: 0;
      font-size: 13px;
      color: var(--ink2);
    }

    /* The Cabin as it stood, so a warm-up can be read climbing down the list */
    .event-temp {
      flex: none;
      font-size: 12.5px;
      color: var(--ink3);
      text-align: right;
      width: 62px;
    }
  `,
})
export class DieselHeaterScreen {
  private readonly state = inject(StateService);
  private readonly dialogs = inject(DialogService);
  private readonly controls = inject(ControlsService);

  protected readonly editing = signal(false);
  private readonly draft = signal<Draft | null>(null);

  protected readonly live = computed(() => this.state.isLive(SOURCE.dieselHeater));

  protected readonly staleBanner = computed(() => {
    const status = this.state.status(SOURCE.dieselHeater);
    if (status === 'online') {
      return null;
    }
    return status === 'offline'
      ? 'Heater manager offline — nothing is controlling the heater. There is no fallback: take over in '
        + 'the heater’s own phone app.'
      : 'Heater manager stale — no status for over 150 s. Values below are the last received.';
  });

  protected readonly heater = computed(() => {
    const h = this.state.state()?.dieselHeater;
    if (!h) {
      return null;
    }

    const stale = !this.live();
    const now = this.state.now();
    const settings = h.settings;
    const level = h.heater?.heatLevel ?? null;
    const on = h.heater?.on ?? false;
    // With no heater reading at all we cannot claim the heater is reachable.
    const reachable = h.heater?.reachable === true;
    // A User Control that does not say which way is treated as the worrying way.
    const tone = stale ? 'stale' : this.activityTone(h.activity, h.userControl?.on !== true);
    const control = h.userControl;

    return {
      activity: h.activity,
      tone,
      bordered: tone !== 'calm' && tone !== 'dim',
      pulse: h.activity === 'Fault Lockout',
      since: h.activitySince
        ? `since ${atTime(h.activitySince)} · ${relative(h.activitySince, now)}`
        : 'start time not reported',
      meaning: this.meaning(h.activity, settings),
      next: this.nextThing(h),
      awayLabel: h.away ? 'Away is on' : 'Away is off',
      awayCta: h.away ? 'Turn Away off…' : 'Turn Away on…',

      userControl: control
        ? {
            tone: control.on ? 'ok' : 'warn',
            title: control.on
              ? `On at Heat Level ${control.heatLevel ?? EMPTY} until ${atTime(control.endsAt)}`
              : `Heater held off until ${atTime(control.endsAt)}`,
            body: control.on
              ? 'Warm-up and Hold stand down until then, and normal control resumes on its own afterward.'
              : 'Warm-up and Hold stand down until then. If the Cabin falls to the Minimum Temperature of '
                + `${num(settings?.minimumTemperatureF, 0)} °F, the manager ends this and heats to protect it.`,
          }
        : null,
      // The manager refuses User Control in Fault Lockout and while disabled.
      canControl: h.activity !== 'Fault Lockout' && h.activity !== 'Disabled',
      hasOverride: h.manualOverride !== null,
      overrideEnds: h.manualOverride?.endsAt ? atTime(h.manualOverride.endsAt) : 'midnight',
      isLockout: h.activity === 'Fault Lockout',
      retries: `${h.faults?.retriesUsed ?? 0} of ${settings?.faultRetries ?? 3} used`,
      retryLine:
        h.faults?.nextRetryAt && h.activity !== 'Fault Lockout'
          ? `Fault Retry ${h.faults.retriesUsed} of ${settings?.faultRetries ?? 3}, next attempt ${atTime(h.faults.nextRetryAt)}`
          : null,
      hasHold: h.hold !== null,
      holdStarted: atTime(h.hold?.startedAt),
      holdEnds: atTime(h.hold?.endsAt),
      holdLimit: settings?.holdLimitMins ?? EMPTY,
      clockBad: h.clockSynchronized === false,
      lastError: h.lastError ? `${h.lastError} · ${relative(h.lastErrorAt, now)}` : null,

      plan: h.warmUpPlan
        ? [
            { k: 'Starts', v: atTime(h.warmUpPlan.startAt) },
            { k: `Reach ${num(h.warmUpPlan.targetF, 0)} °F by`, v: atTime(h.warmUpPlan.reachBy) },
            { k: 'Wake Target', v: `${atTime(h.warmUpPlan.wakeAt)} · ${num(h.warmUpPlan.targetF, 0)} °F` },
            { k: 'Heat Level cap', v: `Heat Level ${h.warmUpPlan.heatLevelCap ?? EMPTY}` },
            { k: 'Estimated fuel', v: `${gallons(h.warmUpPlan.estimatedFuelGal)} gal` },
            { k: 'Extra learning margin', v: h.warmUpPlan.extraLearningMargin ? 'yes' : 'no' },
          ]
        : [],
      planUnreachable: h.warmUpPlan !== null && !h.warmUpPlan.reachable,
      planAbsent: h.warmUpPlan ? null : this.planAbsent(h),

      modelHead: `${h.heatModel?.warmUpsLearned ?? 0} Warm-ups learned`,
      modelNote:
        (h.heatModel?.warmUpsLearned ?? 0) >= 5
          ? 'The Heat Model is fitted and starting on its own estimates.'
          : 'Until it has learned 5 Warm-ups it deliberately starts an hour earlier than it needs to.',
      model: [
        { k: 'History', v: h.heatModel?.minutesLearned === null || h.heatModel === null ? EMPTY : `${h.heatModel.minutesLearned} min` },
        { k: 'Last fitted', v: h.heatModel?.fittedAt ? relative(h.heatModel.fittedAt, now) : 'not yet' },
        {
          k: 'Loss per minute',
          v: h.heatModel?.lossPerMinute === null || h.heatModel === null ? 'not learned' : `${num(h.heatModel.lossPerMinute, 3)} °F`,
        },
        {
          k: 'Start delay',
          v: h.heatModel?.startDelayMins === null || h.heatModel === null ? 'not learned' : `${num(h.heatModel.startDelayMins, 1)} min`,
        },
      ],

      reachable,
      readingNote: !h.heater ? 'no reading yet' : reachable ? 'live' : 'last reading — heater unreachable',
      running: on ? 'Running' : 'Off',
      runTone: stale ? 'stale' : on ? 'ok' : 'dim',
      runState: h.heater?.runState ?? EMPTY,
      steps: [1, 2, 3, 4].map((step) => on && level !== null && step <= level),
      // Never name a Heat Level the heater did not report.
      level: level === null ? `Heat Level ${EMPTY}` : `Heat Level ${level}`,
      mode: h.heater?.mode ?? EMPTY,
      fault: !h.heater ? EMPTY : h.heater.faultCode === null ? 'No fault' : `Fault code ${h.heater.faultCode}`,
      faulted: (h.heater?.faultCode ?? null) !== null,
      lastFault: !h.heater
        ? EMPTY
        : h.heater.lastFaultCode === null
          ? 'No fault history'
          : `Last fault code ${h.heater.lastFaultCode}`,
      volts: num(h.heater?.supplyVoltage, 1),
      cabin: temp(h.cabin?.temperatureF),
      outside: temp(h.outsideTemperatureF),
      intake: temp(h.intakeTemperatureF),
      panel: temp(h.panelTemperatureF),

      settings: settings
        ? [
            { k: 'Minimum Temperature', v: `${num(settings.minimumTemperatureF, 0)} °F` },
            { k: 'Hysteresis', v: `${num(settings.hysteresisF, 0)} °F` },
            { k: 'Fault Retries', v: `${settings.faultRetries}` },
            { k: 'Wake Target time', v: settings.wakeTarget.time },
            { k: 'Wake Target temperature', v: `${num(settings.wakeTarget.temperatureF, 0)} °F` },
            { k: 'Hold Limit', v: `${settings.holdLimitMins} min` },
            { k: 'Warm-up Margin', v: `${settings.warmUpMarginMins} min` },
          ]
        : [],

      sender: num(h.fuel?.senderLevelPct, 1),
      transferPump: h.fuel?.transferPumpState ?? 'Unknown',
      gallons: h.fuel?.auxTankGal === null || h.fuel === null ? null : gallons(h.fuel.auxTankGal),
      gallonsEstimated: h.fuel?.fuelDepthExtrapolated ?? false,
      gallonsEmpty: `Not available yet — ${h.fuel?.calibrationPoints ?? 0} Fuel Calibration point${
        (h.fuel?.calibrationPoints ?? 0) === 1 ? '' : 's'
      } of the 2 needed to read a depth`,
      canMeasure: h.fuel?.transferPumpState !== 'Pumping' && (h.fuel?.transferPumpKnown ?? false),
      fuel: [
        {
          k: 'Fuel Depth',
          v:
            h.fuel?.fuelDepthCm === null || h.fuel === null
              ? EMPTY
              : `${num(h.fuel.fuelDepthCm, 1)} cm${h.fuel.fuelDepthExtrapolated ? ' · estimated' : ''}`,
          reset: false,
        },
        { k: 'Fuel Consumed', v: `${gallons(h.fuel?.fuelConsumedGal)} gal`, reset: true },
        {
          k: 'Counting since',
          v: h.fuel?.fuelConsumedSince ? relative(h.fuel.fuelConsumedSince, now) : EMPTY,
          reset: false,
        },
        { k: 'Fuel Calibration points', v: `${h.fuel?.calibrationPoints ?? 0}`, reset: false },
        { k: 'Learned fuel-use factor', v: num(h.fuel?.fuelUseFactor, 2), reset: false },
      ],

      events: h.recentEvents.map((event, index) => ({
        // Two events can share a timestamp, and a duplicate track key stops the list rendering.
        key: `${event.at}-${index}`,
        // The list can span past midnight, so an hour alone is ambiguous.
        time: atDateTime(event.at),
        sentence: event.sentence,
        tone: event.tone,
        temp: event.cabinTemperatureF === null ? EMPTY : `${temp(event.cabinTemperatureF)} °F`,
      })),
    };
  });

  protected readonly fields = computed<Field[]>(() => {
    const draft = this.draft();
    if (!draft) {
      return [];
    }

    const floor = this.wakeFloor(draft);
    return [
      { key: 'minimumTemperatureF', label: 'Minimum Temperature', hint: '35–70 °F', value: draft.minimumTemperatureF, invalid: !inRange(draft.minimumTemperatureF, 35, 70) },
      { key: 'hysteresisF', label: 'Hysteresis', hint: '1–10 °F', value: draft.hysteresisF, invalid: !inRange(draft.hysteresisF, 1, 10) },
      { key: 'faultRetries', label: 'Fault Retries', hint: '0–3', value: draft.faultRetries, invalid: !inRange(draft.faultRetries, 0, 3) },
      { key: 'wakeTime', label: 'Wake Target time', hint: 'HH:mm Mountain', value: draft.wakeTime, invalid: !/^([01]\d|2[0-3]):[0-5]\d$/.test(draft.wakeTime.trim()) },
      { key: 'wakeTemperatureF', label: 'Wake Target temperature', hint: `at least ${floor} °F, at most 80`, value: draft.wakeTemperatureF, invalid: !inRange(draft.wakeTemperatureF, floor, 80) },
      { key: 'holdLimitMins', label: 'Hold Limit', hint: '15–720 min', value: draft.holdLimitMins, invalid: !inRange(draft.holdLimitMins, 15, 720) },
      { key: 'warmUpMarginMins', label: 'Warm-up Margin', hint: '0–120 min', value: draft.warmUpMarginMins, invalid: !inRange(draft.warmUpMarginMins, 0, 120) },
    ];
  });

  protected readonly formError = computed(() => {
    const bad = this.fields().filter((field) => field.invalid);
    if (!bad.length) {
      return null;
    }
    if (bad.some((field) => field.key === 'wakeTemperatureF')) {
      return `Wake Target temperature must be at least Minimum Temperature + Hysteresis (${this.wakeFloor(this.draft()!)} °F) and at most 80 °F.`;
    }
    return 'Check the highlighted fields — each has its own range.';
  });

  protected startEdit(): void {
    const settings = this.state.state()?.dieselHeater?.settings;
    if (!settings) {
      return;
    }
    this.draft.set({
      minimumTemperatureF: String(settings.minimumTemperatureF),
      hysteresisF: String(settings.hysteresisF),
      faultRetries: String(settings.faultRetries),
      wakeTime: settings.wakeTarget.time,
      wakeTemperatureF: String(settings.wakeTarget.temperatureF),
      holdLimitMins: String(settings.holdLimitMins),
      warmUpMarginMins: String(settings.warmUpMarginMins),
    });
    this.editing.set(true);
  }

  protected cancelEdit(): void {
    this.editing.set(false);
    this.draft.set(null);
  }

  protected setField(key: keyof Draft, event: Event): void {
    const draft = this.draft();
    if (!draft) {
      return;
    }
    this.draft.set({ ...draft, [key]: (event.target as HTMLInputElement).value });
  }

  protected saveSettings(): void {
    const draft = this.draft();
    if (!draft || this.formError()) {
      return;
    }

    this.dialogs.open({
      title: 'Save heater settings?',
      message:
        `Minimum Temperature ${draft.minimumTemperatureF} °F with ${draft.hysteresisF} °F Hysteresis. `
        + `Wake Target ${draft.wakeTemperatureF} °F at ${draft.wakeTime}, Warm-up Margin `
        + `${draft.warmUpMarginMins} min, Hold Limit ${draft.holdLimitMins} min, ${draft.faultRetries} `
        + 'Fault Retries. Settings are all-or-nothing.',
      cta: 'Save settings',
      tone: 'ok',
      pendingLabel: 'Sending to the heater manager…',
      run: async () => {
        const outcome = await this.state.send('/api/diesel-heater/config', {
          minimumTemperatureF: Number(draft.minimumTemperatureF),
          hysteresisF: Number(draft.hysteresisF),
          faultRetries: Number(draft.faultRetries),
          wakeTarget: { time: draft.wakeTime.trim(), temperatureF: Number(draft.wakeTemperatureF) },
          holdLimitMins: Number(draft.holdLimitMins),
          warmUpMarginMins: Number(draft.warmUpMarginMins),
        });
        if (outcome.ok) {
          this.cancelEdit();
        }
        return outcome;
      },
    });
  }

  protected release(): void {
    this.controls.releaseOverride();
  }

  protected clearLockout(): void {
    this.controls.clearLockout();
  }

  protected endHold(): void {
    this.controls.endHold();
  }

  protected toggleAway(): void {
    this.controls.toggleAway();
  }

  protected runHeater(): void {
    this.controls.setHeater();
  }

  protected releaseUserControl(): void {
    this.controls.releaseUserControl();
  }

  protected measure(): void {
    const sender = this.state.state()?.dieselHeater?.fuel?.senderLevelPct;
    this.dialogs.open({
      title: 'Record a fuel measurement',
      message: `Pairs a Fuel Depth with the Sender Level now (${num(sender, 1)} %). Two points anywhere give a depth at every level; one on each side of a level makes that one exact rather than estimated.`,
      cta: 'Record measurement',
      tone: 'ok',
      pendingLabel: 'Recording…',
      input: {
        label: 'Fuel Depth, measured from the Aux Tank’s inside bottom',
        unit: 'cm',
        placeholder: '18.4',
        validate: (raw) => {
          const value = Number(raw.trim());
          if (!/^\d+(\.\d+)?$/.test(raw.trim()) || Number.isNaN(value)) {
            return 'Enter the depth in centimeters, for example 18.4.';
          }
          if (value <= 0 || value > 23.5) {
            return 'The Aux Tank is 23.5 cm deep inside, so the measurement must be above 0 and at most 23.5 cm.';
          }
          return null;
        },
      },
      run: async ({ input }) => this.command('recordFuelMeasurement', { fuelDepthCm: Number(input) }),
    });
  }

  protected resetFuel(): void {
    const consumed = gallons(this.state.state()?.dieselHeater?.fuel?.fuelConsumedGal);
    this.dialogs.open({
      title: 'Reset Fuel Consumed?',
      message: `The count starts over from now. The current figure of ${consumed} gal is not kept.`,
      cta: 'Reset',
      tone: 'alarm',
      pendingLabel: 'Resetting…',
      run: async () => this.command('resetFuelConsumed'),
    });
  }

  protected disableManager(): void {
    this.dialogs.open({
      title: 'Turn the heater manager off?',
      message:
        'Nothing will then protect the Minimum Temperature — no Warm-up, no Hold, and the Cabin can fall '
        + 'as cold as the weather takes it. The heater itself stays reachable in its own app.',
      cta: 'Turn off',
      tone: 'alarm',
      pendingLabel: 'Disabling…',
      run: async () => this.state.send('/api/diesel-heater/config', { enabled: false }),
    });
  }

  private command(command: string, args?: Record<string, unknown>) {
    return this.state.send('/api/diesel-heater/command', { command, arguments: args ?? null });
  }

  private wakeFloor(draft: Draft): number {
    const min = Number(draft.minimumTemperatureF);
    const hysteresis = Number(draft.hysteresisF);
    return Number.isFinite(min) && Number.isFinite(hysteresis) ? min + hysteresis : 46;
  }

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

  private meaning(activity: string, settings: DieselHeaterSettings | null): string {
    switch (activity) {
      case 'Minimum':
        return `Watching the Cabin. The heater starts if it reaches the Minimum Temperature of ${num(settings?.minimumTemperatureF, 0)} °F.`;
      case 'Warm-up':
        return 'Running now to reach the Wake Target in time.';
      case 'Hold':
        return 'At the target, keeping it there until the wake time or the Hold Limit.';
      case 'Manual Override':
        return 'Someone worked the heater by hand. All control is paused — including the Minimum Temperature — until midnight or until released.';
      case 'User Control':
        return 'Someone asked the manager to run the heater a particular way. It does so until the time is up, then goes back to normal control — and protects the Minimum Temperature throughout.';
      case 'Fault Lockout':
        return 'The heater failed its Fault Retries. Nothing will start it until a person clears it.';
      case 'Disabled':
        return 'Turned off in settings. Nothing is protecting anything.';
      default:
        return '';
    }
  }

  private planAbsent(h: NonNullable<NonNullable<ReturnType<StateService['state']>>['dieselHeater']>): string {
    if (!h.enabled) {
      return 'Disabled in settings — nothing is protecting the Cabin.';
    }
    if (h.away) {
      return 'Away — only the Minimum Temperature is kept. No Warm-up, no Hold.';
    }
    if (h.rationing) {
      return 'Rationing — the Aux Tank cannot be refilled, so Warm-ups and Holds stand down. Only the Minimum Temperature is protected.';
    }
    if (h.clockSynchronized === false) {
      return 'Waiting for the clock to be set. Warm-ups and Holds are on hold; Minimum Temperature protection carries on.';
    }
    if (h.activity === 'Hold') {
      return 'No Warm-up Plan while holding the target.';
    }
    if (h.activity === 'Manual Override') {
      return 'No Warm-up Plan during a Manual Override.';
    }
    if (h.activity === 'User Control') {
      return 'No Warm-up Plan during User Control. It comes back when User Control ends.';
    }
    if (h.activity === 'Fault Lockout') {
      return 'No Warm-up Plan during a Fault Lockout.';
    }
    return 'No Warm-up Plan for the next Wake Target.';
  }

  private nextThing(h: NonNullable<NonNullable<ReturnType<StateService['state']>>['dieselHeater']>): string {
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
}

function inRange(raw: string, low: number, high: number): boolean {
  const text = raw.trim();
  if (!/^\d+(\.\d+)?$/.test(text)) {
    return false;
  }
  const value = Number(text);
  return value >= low && value <= high;
}
