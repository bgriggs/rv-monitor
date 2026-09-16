import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { relative } from '../../core/format';
import { SourceStatus } from '../../core/models';
import { StateService } from '../../core/state.service';

interface HealthRow {
  key: string;
  name: string;
  detail: string;
  status: SourceStatus;
  label: string;
  tone: string;
  ago: string;
}

@Component({
  selector: 'app-health',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="health">
      @for (row of rows(); track row.key) {
        <section class="card row" [class]="'tone-' + row.tone" [class.bordered]="row.status !== 'online'">
          <span class="dot lg" [class.pulse]="row.status === 'offline'"></span>
          <div class="who">
            <div class="name">{{ row.name }}</div>
            <div class="detail">{{ row.detail }}</div>
          </div>
          <span class="badge tone-fg" [style.border-color]="'var(--tone)'">{{ row.label }}</span>
          <span class="ago mono">{{ row.ago }}</span>
        </section>
      } @empty {
        <section class="card">
          <span class="eyebrow">System health</span>
          <p class="note">Waiting for the first report from the dashboard service.</p>
        </section>
      }
      <p class="note foot">
        Stale or offline sources are drawn in violet with a dashed banner everywhere their values appear,
        and their controls are disabled — so an old number never reads as a live one.
      </p>
    </div>
  `,
  styles: `
    .health {
      max-width: 820px;
      display: flex;
      flex-direction: column;
      gap: 12px;
    }

    .row {
      flex-direction: row;
      align-items: center;
      gap: 16px;
    }

    .row.bordered {
      border-color: var(--tone);
    }

    .who {
      flex: 1;
      min-width: 0;
    }

    .name {
      font-size: 15px;
      font-weight: 600;
    }

    .detail {
      font-size: 12.5px;
      color: var(--ink2);
      margin-top: 3px;
    }

    .badge {
      font-size: 12.5px;
      font-weight: 600;
      padding: 5px 11px;
    }

    .ago {
      flex: none;
      font-size: 13px;
      color: var(--ink2);
      width: 150px;
      text-align: right;
    }

    .foot {
      padding: 4px 2px;
      line-height: 1.6;
    }
  `,
})
export class HealthScreen {
  private readonly state = inject(StateService);

  protected readonly rows = computed<HealthRow[]>(() => {
    const now = this.state.now();
    return this.state.sources().map((source) => {
      const status = this.state.status(source.key);
      return {
        key: source.key,
        name: source.name,
        detail: source.detail,
        status,
        label: status === 'online' ? 'Online' : status === 'stale' ? 'Stale' : 'Offline',
        tone: status === 'online' ? 'ok' : status === 'stale' ? 'stale' : 'alarm',
        ago: this.age(source.lastMessageAt, status, now),
      };
    });
  });

  private age(lastMessageAt: string | null, status: SourceStatus, now: number): string {
    if (!lastMessageAt) {
      return status === 'online' ? 'live' : 'never heard';
    }
    const text = relative(lastMessageAt, now);
    return status === 'online' ? `live · ${text}` : text;
  }
}
