# Dev Plan — Implementation

How the dashboard in [design_handoff_rv_dashboard/](design_handoff_rv_dashboard/README.md) gets built. Architecture and the device contracts are in [PLAN.md](PLAN.md); this is the build order.

Started 2026-09-16.

## Stack

| Layer | Choice |
|---|---|
| Backend | ASP.NET Core on .NET 10 — minimal API + SignalR, `src/RvMonitor.Server` |
| MQTT | MQTTnet 5 (one client per broker; 3.1.1 for the ESP32) |
| Frontend | **Angular 22** standalone components, signals, `web/` |
| Realtime | SignalR (`@microsoft/signalr`), full snapshot on connect then ~1 Hz pushes |
| Tests | xUnit, `tests/RvMonitor.Tests` |
| Deploy | Self-contained `linux-x64` → `rv-server`, systemd, port 80 |

Angular replaces the React suggestion in PLAN.md at the owner's request. The design handoff is framework-neutral ("recreate it in the target codebase's environment"), so the tokens, geometry and copy carry over unchanged.

## Ground rules

- **The design is the spec.** Tokens, sizes, radii, copy and vocabulary come from the handoff verbatim. The prototype's scenario switchers and the Generator/heater preview buttons are not shipped.
- **Never invent a number.** Anything the devices don't publish is an explicit empty state, never a zero.
- **Commanded, not measured.** Valve, relays and pump states are what was commanded; the copy says so.
- **Safety first on writes.** Settings writes are fine; equipment commands (generator, transfer pump, heater) are built and unit-tested but not fired at real hardware during the overnight build.
- Each phase ends with an independent review by a separate agent over the working diff, findings triaged, then one commit.

## Phases

| # | Phase | Done when |
|---|---|---|
| 1 | Backend foundation + Victron source | `dotnet test` green; `GET /api/state` returns live Victron values on the LAN |
| 2 | The other four sources | All five sources live in one `RvState`, each with its own health and staleness |
| 3 | Angular shell + design system | Tokens, theme toggle, nav, header, alert strip, SignalR client; System health screen on live data |
| 4 | Overview, Power, Temperatures | Three screens matching the design at 1440×900 with live data |
| 5 | Generator, Freeze protection, Heater fuel, Diesel heater, Phone view | All nine nav destinations render every designed state |
| 6 | Commands and the confirmation flow | `confirm → pending → applied / rejected` end to end; settings writes verified against the real controllers |
| 7 | Deploy | `http://rv-server/` serves the dashboard and survives a reboot |
| 8 | Polish | Fidelity pass against the design, empty/stale states, docs |

### Phase 1 — Backend foundation + Victron

- `RvState` and its sub-records (battery, pv, inverter, acLoads, acInput, generator, temperatures, circulate, tankHeat, fuelPump, dieselHeater, sources), all nullable where the device can be silent.
- `StateStore`: single writer, immutable snapshots, change coalescing, ≤2 Hz fan-out.
- `VictronSource`: portal discovery from `N/+/system/0/Serial`, keepalive every 30 s (`suppress-republish` after the first), targeted subtree subscriptions, instance discovery, enum mapping (`State`, `Mode`, `Source`, MPPT stage, alarms).
- SignalR `StateHub` (`/hub/state`) + `GET /api/state` for a snapshot.
- Mock mode replaying `docs/reference/cerbo-topics-2026-09-13.json`, so the UI can be built off-LAN.
- Tests: topic→state mapping from the captured snapshot, enum edges, staleness transitions.

### Phase 2 — The other four sources

- `CirculateSource` (`rv/circulate/#`), `TankHeatSource` (`rv/tank-controller/#` + `/api/status` every 60 s for events), `FuelPumpSource` (MQTT 3.1.1, 1 Hz, derives `stateSince`/manual run time), `DieselHeaterSource` (`rv/diesel-heater/#` on `127.0.0.1`, merges `status` + `config`, keeps the last 50 events).
- Per-source staleness: Victron 30 s, circulate/tank 150 s, fuel pump 15 s, heater 150 s; offline from `availability` or a dropped connection.
- Sensor cross-reference: each controller's `SensorVRMInstance` → the Cerbo sensor's `CustomName`, so the UI can say "Following: Tanks".
- Client IDs must not collide with the services' own (`diesel-heater-*`, `circulate-water-*`, `tank-controller-*`).

### Phase 3 — Angular shell + design system

- `styles.css` carrying the token set (dark default, `[data-theme="light"]` override), Instrument Sans + JetBrains Mono, `font-variant-numeric: tabular-nums`, and the `pulse`/`spin`/`flow*` keyframes.
- `StateService`: SignalR connection with reconnect, `signal<RvState>`, plus a 1 Hz clock signal for relative times.
- Shell: 54px header (wordmark, clock, theme toggle), alert strip, 178px nav with per-area dots, scrolling main.
- Formatting: `°F` one decimal, gallons two, percent one, volts one, Mountain Time 12-hour, relative times.
- Alert derivation in one place, feeding both the strip and the nav dots.

### Phase 4–5 — Screens

Built in the handoff's own order of importance, each against the live `RvState`, with the designed empty, stale, offline and alarm states. Every value that can be `null` gets its designed placeholder.

### Phase 6 — Commands

- `POST /api/generator/start|stop`, `/api/fuel-pump/on|off|auto`, `PATCH /api/circulate/config`, `/api/tank-heat/config`, `/api/diesel-heater/config`, `POST /api/diesel-heater/command`.
- Each returns a command id; the outcome is confirmed by the resulting state change or the device's own result topic, then pushed over SignalR. Timeouts: fuel pump 3 s, generator 20 s, settings 5 s, heater commands 35 s.
- Guards: fuel-pump manual run limited to 150 s by the backend with an automatic OFF; every control disabled while its source is stale or offline; heater commands never touch the Tuya controller.
- Audit log of every command and outcome.

### Phase 7 — Deploy

`deploy/deploy.ps1` mirroring `hln-diesel-controller`: publish self-contained `linux-x64`, stage beside the running build, swap under `systemd-run` with rollback. Unit runs as `bg` with `AmbientCapabilities=CAP_NET_BIND_SERVICE` for port 80.

## Out of scope tonight

History charts and the alert rules engine (PLAN.md phase 7). The design already shows the 24-hour charts as a dashed "PLANNED" placeholder, so the screens are complete without them.
