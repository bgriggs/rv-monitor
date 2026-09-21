import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { RvState, SourceHealth, SourceStatus } from './models';

/** The Angular dev server runs on 4200; in production the API serves the app from the same origin. */
export const API_BASE = location.port === '4200' ? `http://${location.hostname}:5080` : '';

const LOST_ANSWER =
  'The connection to the dashboard dropped before the answer came back. The command may have gone through, '
  + 'so check before trying again.';

export interface CommandOutcome {
  ok: boolean;
  /**
   * The device never answered, so whether it acted is genuinely unknown. The fuel pump acknowledges
   * nothing and both controller reply topics can lose a message, so this is a real third outcome —
   * telling someone "not applied" when the pump is in fact running is its own kind of lie.
   */
  unknown?: boolean;
  message?: string;
}

@Injectable({ providedIn: 'root' })
export class StateService {
  private readonly _state = signal<RvState | null>(null);
  private readonly _connected = signal(false);
  private readonly _now = signal(Date.now());
  private connection?: HubConnection;

  /** The whole dashboard state, or null before the first message arrives. */
  readonly state = this._state.asReadonly();

  /** Whether the browser's own feed is up. Everything is unknown while it is not. */
  readonly connected = this._connected.asReadonly();

  /** Ticks once a second, so relative times and countdowns move without re-rendering on every frame. */
  readonly now = this._now.asReadonly();

  readonly sources = computed<SourceHealth[]>(() => {
    const state = this._state();
    return state ? Object.values(state.sources) : [];
  });

  constructor() {
    const tick = setInterval(() => this._now.set(Date.now()), 1000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(tick);
      void this.connection?.stop();
    });

    void this.prime();
    void this.connect();
  }

  /**
   * Freshness of one source. With the feed down we know nothing at all, so everything reads offline
   * rather than leaving the last values looking live.
   */
  status(key: string): SourceStatus {
    if (!this._connected()) {
      return 'offline';
    }
    return this._state()?.sources[key]?.status ?? 'offline';
  }

  /** True when a source's values can be trusted as current — which is also what enables its controls. */
  isLive(key: string): boolean {
    return this.status(key) === 'online';
  }

  async send(path: string, body?: unknown): Promise<CommandOutcome> {
    try {
      const response = await fetch(`${API_BASE}${path}`, {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: body === undefined ? undefined : JSON.stringify(body),
      });

      // A server-side failure is not the device refusing: the request may well have been sent on before it.
      if (response.status >= 500) {
        return { ok: false, unknown: true, message: LOST_ANSWER };
      }

      const text = await response.text();
      const payload = text ? (JSON.parse(text) as { ok?: boolean; unknown?: boolean; message?: string }) : {};
      return {
        ok: response.ok && payload.ok !== false,
        unknown: payload.unknown === true,
        message: payload.message,
      };
    } catch {
      // The request may have reached the dashboard, and the device, before the connection went. The wall
      // panel is on Wi-Fi and a User Control can take 40 s to answer, so this is a real case, and "Not
      // applied" would be the wrong thing to tell someone whose heater is in fact being held off.
      return { ok: false, unknown: true, message: LOST_ANSWER };
    }
  }

  /** One HTTP read so the first paint does not wait on the WebSocket handshake. */
  private async prime(): Promise<void> {
    try {
      const response = await fetch(`${API_BASE}/api/state`);
      if (response.ok) {
        this._state.set((await response.json()) as RvState);
      }
    } catch {
      // The hub connection is the real feed; a failure here only delays the first paint.
    }
  }

  private async connect(): Promise<void> {
    const connection = new HubConnectionBuilder()
      .withUrl(`${API_BASE}/hub/state`)
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
      .configureLogging(LogLevel.Warning)
      .build();

    connection.on('state', (state: RvState) => {
      this._state.set(state);
      this._connected.set(true);
    });

    connection.onreconnecting(() => this._connected.set(false));
    connection.onreconnected(() => this._connected.set(true));
    connection.onclose(() => {
      this._connected.set(false);
      // withAutomaticReconnect gives up eventually; on a dashboard that is meant to stay open for weeks,
      // keep trying.
      setTimeout(() => void this.start(connection), 5000);
    });

    this.connection = connection;
    await this.start(connection);
  }

  private async start(connection: HubConnection): Promise<void> {
    if (connection.state !== HubConnectionState.Disconnected) {
      return;
    }
    try {
      await connection.start();
      this._connected.set(true);
    } catch {
      this._connected.set(false);
      setTimeout(() => void this.start(connection), 5000);
    }
  }
}
