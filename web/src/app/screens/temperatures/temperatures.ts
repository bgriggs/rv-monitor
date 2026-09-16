import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { EMPTY, atTime, num, temp } from '../../core/format';
import { SOURCE, TemperatureSensor } from '../../core/models';
import { StateService } from '../../core/state.service';

interface SensorCard {
  id: string;
  name: string;
  temp: string;
  unit: string;
  badge: string;
  tone: string;
  humidity: string;
  pressure: string;
  battery: string;
  batteryWarn: boolean;
}

/** Freezing, in °F: at or below this the design turns a sensor amber. */
const FREEZING = 34;

@Component({
  selector: 'app-temperatures',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid">
      @for (sensor of sensors(); track sensor.id) {
        <section class="card sensor" [class]="'tone-' + sensor.tone">
          <div class="head">
            <span class="name">{{ sensor.name }}</span>
            <span class="badge tone-fg" [style.border-color]="'var(--tone)'">{{ sensor.badge }}</span>
          </div>
          <div class="reading">
            <span class="big tone-fg">{{ sensor.temp }}</span>
            <span class="unit">{{ sensor.unit }}</span>
          </div>
          <div class="chart">24 H CHART — PLANNED</div>
          <div class="detail">
            <span>{{ sensor.humidity }}<span class="muted"> % RH</span></span>
            <span>{{ sensor.pressure }}<span class="muted"> hPa</span></span>
          </div>
          <div class="battery" [class.warn]="sensor.batteryWarn">Sensor battery {{ sensor.battery }}</div>
        </section>
      } @empty {
        <section class="card">
          <span class="eyebrow">Temperatures</span>
          <p class="note">No sensors reported yet.</p>
        </section>
      }
    </div>
  `,
  styles: `
    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(280px, 1fr));
      gap: 14px;
      max-width: 1760px;
    }

    .sensor {
      border-color: var(--tone, var(--line));
      gap: 11px;
    }

    .name {
      font-size: 13.5px;
      font-weight: 600;
      color: var(--ink);
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .reading {
      display: flex;
      align-items: flex-end;
      gap: 5px;
      line-height: 0.95;
    }

    .reading .big {
      font-size: 44px;
    }

    .reading .unit {
      font-size: 16px;
      margin-bottom: 4px;
    }

    .chart {
      height: 44px;
      border-radius: 9px;
      border: 1px dashed var(--line);
      display: flex;
      align-items: center;
      justify-content: center;
      font-family: var(--mono);
      font-size: 10.5px;
      letter-spacing: 0.08em;
      color: var(--ink3);
    }

    .detail {
      display: flex;
      gap: 16px;
      font-size: 12.5px;
      color: var(--ink2);
    }

    .battery {
      font-size: 11.5px;
      color: var(--ink3);
    }

    .battery.warn {
      color: var(--warn);
    }
  `,
})
export class TemperaturesScreen {
  private readonly state = inject(StateService);

  protected readonly sensors = computed<SensorCard[]>(() => {
    const live = this.state.isLive(SOURCE.victron);
    return (this.state.state()?.temperatures ?? []).map((sensor) => this.card(sensor, live));
  });

  private card(sensor: TemperatureSensor, victronLive: boolean): SensorCard {
    const freezing = sensor.tempF !== null && sensor.tempF <= FREEZING;
    const tone = !sensor.reporting || !victronLive ? 'stale' : freezing ? 'warn' : sensor.lowBattery ? 'warn' : 'calm';

    return {
      id: sensor.id,
      name: sensor.name,
      temp: sensor.reporting ? temp(sensor.tempF) : EMPTY,
      unit: sensor.reporting ? '°F' : '',
      badge: !sensor.reporting ? 'Not reporting' : sensor.lowBattery ? 'Battery low' : 'Reporting',
      tone,
      humidity: sensor.reporting ? num(sensor.humidity, 0) : EMPTY,
      pressure: num(sensor.pressureHpa, 1),
      battery: this.batteryText(sensor),
      batteryWarn: sensor.lowBattery || !sensor.reporting,
    };
  }

  private batteryText(sensor: TemperatureSensor): string {
    if (!sensor.reporting) {
      // A paired tag that has gone silent: say when it was last heard rather than implying it is fine.
      return sensor.lastReadingAt
        ? `unknown — paired, no data since ${atTime(sensor.lastReadingAt)}`
        : 'unknown — paired, no data';
    }
    if (sensor.lowBattery) {
      return 'low — replace soon';
    }
    return sensor.sensorBatteryV === null ? 'good' : `good · ${num(sensor.sensorBatteryV, 2)} V`;
  }
}
