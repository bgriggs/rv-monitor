# RV Monitor — Plan

Status: draft, 2026-09-13.

## 1. Goal

A dashboard website hosted on the RV's LAN. It brings the Victron power system and the four custom controllers together on one screen, with controls where it's safe to offer them. It's viewed in a browser on a PC-sized screen.

**v1 scope**
- **Victron:** battery SOC, DC system, both PV chargers, AC loads, shore input, every temperature sensor, and manual generator start/stop.
- **Water line circulation:** status and stage settings.
- **Tank heaters:** status, on/off thresholds, and relay history.
- **Diesel heater fuel pump:** aux tank level, pump state, and ON/OFF/AUTO controls.
- **Diesel heater:** what the diesel-heater service is doing (Minimum Temperature, Warm-up, Hold, Manual Override, Fault Lockout), the heater's state, the Warm-up Plan, fuel used, and its settings and commands. The dashboard never commands the heater itself.
- **Everything:** per-source connection health (online / stale / offline).

**Later phases:** history charts, alerts, and the controller firmware and service improvements listed in §9.

Reference docs:
- [victron-data-map.md](victron-data-map.md): every Cerbo topic used, with enums and live samples
- [controllers-data-map.md](controllers-data-map.md): the four controllers' interfaces, payloads and quirks
- [claude-design-prompt.md](claude-design-prompt.md): prompt to start the UI in Claude Design
- [reference/cerbo-topics-2026-09-13.json](reference/cerbo-topics-2026-09-13.json): full Cerbo topic snapshot, usable as mock data

## 2. What the investigation found

| Source | How we talk to it | Notes |
|---|---|---|
| Cerbo GX `192.168.10.100` | MQTT 1883 (dbus-flashmq), portal `102c6b644fe6` | Needs a keepalive every < 60 s. Writes go to `W/` topics. No auth. |
| circulate `192.168.10.50` | MQTT 1883 → `rv/circulate/#` | Retained status, config and availability. Config can be edited over MQTT. No manual command. |
| tank-controller `192.168.10.241` | MQTT 1883 → `rv/tank-controller/#` (+ HTTP `/api/status` for events) | Same pattern as circulate. Threshold edits briefly cycle the heaters off. |
| heater-controller `192.168.10.240` | MQTT **3.1.1** 1883 → `heater-controller/#` | The device is its own broker. Status every 1 s. Commands `ON/OFF/AUTO` get no acknowledgment. |
| diesel-heater service on `rv-server` `192.168.10.190` | MQTT 1883 → `rv/diesel-heater/#` | Retained status, config and availability; `config/set` and `command` answered on `…/result` with the request's `requestId`. It alone commands the heater's Tuya WiFi controller. |

Key constraints:
1. **A backend is required.** Four of the five brokers have no WebSocket listener, the HTTP endpoints send no CORS headers, and writes need safety logic (fuel pump run limit, command confirmation) that must not live in a browser tab.
2. **There are five separate brokers.** The backend connects to each directly: four across the LAN, and the diesel-heater one on localhost. A central broker plus bridges would add a moving part for no gain, since the ESP32 has no retain or LWT.
3. **Nothing has auth.** Everything is LAN-trust, and the dashboard follows suit: no login or PIN (decided). It must not be exposed beyond the LAN.
4. **Most device states are *commanded*, not measured** (valve, relays, pump). The UI should word them as "Valve: open" rather than implying flow is confirmed.

## 3. Architecture

```mermaid
flowchart LR
  subgraph LAN["RV LAN 192.168.10.0/24"]
    cerbo["Cerbo GX<br/>.100 · MQTT 1883"]
    circ["circulate Pi<br/>.50 · Mosquitto 1883"]
    tank["tank-controller Pi<br/>.241 · Mosquitto 1883 · HTTP 80"]
    pump["heater-controller ESP32<br/>.240 · PicoMQTT 1883"]
    subgraph host["rv-server .190 (Ubuntu 26.04 x86-64)"]
      diesel["diesel-heater.service<br/>+ local Mosquitto 1883"]
      api["ASP.NET Core backend<br/>source adapters · state store<br/>command service · history"]
      spa["React UI (static files)"]
    end
    browser["PC browser"]
  end
  cerbo <-->|"N/ R/ W/"| api
  circ <-->|"rv/circulate/#"| api
  tank <-->|"rv/tank-controller/#"| api
  pump <-->|"heater-controller/#"| api
  diesel <-->|"rv/diesel-heater/# (localhost)"| api
  api -->|"SignalR state stream"| browser
  browser -->|"REST commands"| api
  api -.->|serves| spa
```

### Backend responsibilities

- **Source adapters**, one per device. Each owns its connection, reconnect loop, parsing and staleness timer, and outputs typed domain state.
  - `VictronSource`
    - Discovers the portal ID from `N/+/system/0/Serial` instead of hard-coding it.
    - Sends `R/<id>/keepalive` every 30 s: empty payload the first time, `suppress-republish` after that.
    - Subscribes to specific subtrees only: `system/0/Dc/#`, `system/0/Ac/#`, `battery/+`, `solarcharger/+` (skipping most of `History`), `vebus/+`, `temperature/+/#`, `generator/0/#`, `digitalinput/+/#`.
    - Discovers device instances dynamically.
  - `CirculateSource` and `TankHeatSource`: MQTT on `rv/.../#`. `TankHeatSource` also polls `/api/status` every 60 s for `recentEvents`.
  - `FuelPumpSource`: MQTT 3.1.1 with client ID ≤ 64 chars. Derives `stateSince` and manual run time from transitions.
  - `DieselHeaterSource`: MQTT on `rv/diesel-heater/#`, connecting to `127.0.0.1:1883` because that service shares the rv-monitor host. Maps the retained status and config into `RvState.dieselHeater`, and correlates `config/set` and `command` results by `requestId`.
- **State store:** a single normalized `RvState` (§4). It coalesces changes and pushes to clients at most 2 Hz over SignalR. New clients get a full snapshot, then deltas.
- **Command service:** REST endpoints (§5).
  - Every command gets an ID and a pending state, and is confirmed by the resulting state change (or times out).
  - All commands are written to an audit log.
  - Controls are refused when their source is stale or offline.
- **Cross-referencing:** maps each controller's `SensorVRMInstance` to the Cerbo sensor `CustomName`, so the UI can show "Following: Tanks". That makes a mis-set sensor visible.
- **History** (phase 7): SQLite with 1-minute samples of SOC, battery V/A, PV W, AC/DC loads, temps and relay states. Keeps 90 days.

### Tech stack

Chosen to match the existing controller repos.

| Layer | Choice | Why |
|---|---|---|
| Backend | .NET 10, ASP.NET Core minimal API, SignalR | Same as tank-controller. SignalR gives realtime push with reconnect. |
| MQTT | MQTTnet 5.2 | Already used in both Pi controllers. It supports 3.1.1 for the ESP32. |
| Logging | NLog → journald | Same as the controllers |
| History | SQLite (`Microsoft.Data.Sqlite`) | Single file, no server, fine for 1-min samples |
| Frontend | React + TypeScript + Vite, `@microsoft/signalr` | Most direct path from a Claude Design handoff. Built into `wwwroot`. |
| Deploy | Self-contained `linux-x64`, systemd unit, `deploy.ps1` over SSH (Posh-SSH) | Mirrors [`hln-diesel-controller/deploy/deploy.ps1`](../../hln-diesel-controller/deploy/deploy.ps1): stage the new build beside the running one, swap it in under `systemd-run` so a dropped SSH connection can't leave it half done, and roll back if it doesn't stay up. |

### Hosting

The host is **`rv-server`**, `192.168.10.190`. Checked over SSH on 2026-09-16:

| | |
|---|---|
| OS | Ubuntu 26.04.1 LTS, kernel 7.0.0-31, **x86-64** |
| Hardware | 4 cores, 7.2 GiB RAM, 57 GB disk (47 GB free) |
| Network | `enp1s0` at 192.168.10.190/24 |
| Clock | UTC, chrony running |
| .NET | **not installed**, so publish self-contained `linux-x64` |
| ICU | libicu78 present (.NET needs it for time zones) |
| Broker | Mosquitto 2.0.22 on 1883, `allow_anonymous true`, no WebSocket listener |
| Listening | only 22, 53 and 1883. **80 and 8080 are free** |
| Already running | `diesel-heater.service` from `/home/bg/diesel-heater`, with state in `/var/lib/diesel-heater` |
| SSH user | `bg`, in the `sudo` group (sudo asks for a password) |

What that means for rv-monitor:
- It shares the box with the diesel-heater manager. That service is the only thing allowed to command the heater, so rv-monitor talks to it only over MQTT and never touches the Tuya controller. There's plenty of headroom: the heater service uses about 94 MB of 7.2 GiB.
- `DieselHeaterSource` connects to `127.0.0.1:1883`. The other three sources are remote.
- Serve the UI on **port 80**. The service runs as `bg`, so the unit needs `AmbientCapabilities=CAP_NET_BIND_SERVICE`.
- The server clock is UTC, so render timestamps in the browser's local time.

**Also reserve DHCP leases** for `.50`, `.190`, `.240` and `.241`. The ESP32 has no static IP option.

## 4. Normalized state model (UI contract)

The UI consumes a single `RvState`. The names below are a starting point; they'll be firmed up once the design exists.

```jsonc
{
  "asOf": "2026-09-14T03:28:05Z",
  "sources": {
    "victron":   { "status": "online", "lastMessageAt": "..." },   // online | stale | offline
    "circulate": { "status": "online", "lastMessageAt": "..." },
    "tankHeat":  { "status": "online", "lastMessageAt": "..." },
    "fuelPump":  { "status": "online", "lastMessageAt": "..." },
    "dieselHeater": { "status": "online", "lastMessageAt": "..." }
  },
  "battery": { "soc": 99.7, "voltage": 13.45, "current": 0.4, "power": 5, "consumedAh": -1.6,
               "capacityAh": 600, "timeToGoSecs": null, "state": "idle", "starterVoltage": null,
               "alarms": [{ "code": "lowStarterVoltage", "level": "alarm" }] },
  "dcSystem": { "power": 71, "current": 5.3 },
  "pv": { "power": 0, "current": 0,
          "chargers": [{ "id": "solarcharger/279", "name": "Solar Bank 1", "power": 0, "pvVoltage": 0,
                         "current": 0, "state": "off", "errorCode": 0, "yieldTodayKwh": 0.0, "maxPowerTodayW": 0 }] },
  "inverter": { "product": "MultiPlus-II 12/3000/120", "mode": "on", "state": "float", "dcPower": 86,
                "l2PassthruOnly": true, "alarms": [] },
  "acLoads": { "power": 620, "l1": { "power": 273, "voltage": 123.2, "current": 2.1 },
               "l2": { "power": 347, "voltage": 123.9, "current": 2.8 }, "frequency": 60.1 },
  "acInput": { "source": "shore", "connected": true, "power": 706, "currentLimitA": 20, "frequency": 60.3,
               "l1": { "power": 358, "voltage": 123.2, "current": 3.4 }, "l2": { "power": 347, "voltage": 123.9, "current": 2.8 } },
  "generator": { "state": "stopped", "runningBy": "stopped", "runtimeSecs": 0, "todayRuntimeSecs": 0,
                 "totalRuntimeHours": 676, "lastStartAt": "2026-09-12T07:11:51Z", "manualTimerSecs": 0,
                 "autoStartEnabled": true, "autoStart": { "socStart": 25, "socStop": 75 },
                 "quietHours": false, "error": null },
  "temperatures": [{ "id": "temperature/30", "name": "Cabin", "tempF": 74.2, "humidity": 35.7,
                     "pressureHpa": 751.6, "sensorBatteryV": 2.96, "lowBattery": false, "connected": true }],
  "circulate": { "tempF": 66.5, "tempReadAt": "...", "sensorName": "Outside", "activeStage": null,
                 "valveOpen": false, "lastCirculationAt": null, "nextCirculationEstimate": null,
                 "lastError": null, "startedAt": "...",
                 "stages": [{ "name": "Stage1", "thresholdF": 36, "everyMins": 20, "durationSecs": 10 },
                            { "name": "Stage2", "thresholdF": 18, "everyMins": 10, "durationSecs": 15 }] },
  "tankHeat": { "tempF": 67.6, "sensorName": "Tanks", "relayOn": false, "relayChangedAt": "...",
                "onHours30d": 0, "onPercent30d": 0, "onBelowF": 34, "offAboveF": 34.5, "recentEvents": [] },
  "fuelPump": { "levelPct": 91.5, "pumpOn": false, "state": "idle", "manual": false, "failsafe": false,
                "stateSince": "...", "manualRunSecs": null, "manualRunLimitSecs": 150 },
  "dieselHeater": { "enabled": true, "away": false, "activity": "warmUp", "activitySince": "...", "rationing": false,
                    "cabinF": 61.8, "cabinSource": "ruuvi",
                    "heater": { "reachable": true, "on": true, "runState": "heating", "heatLevel": 4, "faultCode": 99 },
                    "warmUpPlan": { "wakeAt": "...", "targetF": 67, "startAt": "...", "reachBy": "...", "estimatedFuelGal": 0.12 },
                    "hold": null, "manualOverride": null, "faults": { "retriesUsed": 0, "nextRetryAt": null },
                    "fuelConsumedGal": 3.42, "fuelConsumedSince": "...", "auxTankGal": 0.91, "lastError": null,
                    "settings": { "minimumTemperatureF": 45, "hysteresisF": 5, "faultRetries": 3,
                                  "wakeTarget": { "time": "07:30", "temperatureF": 67 }, "holdLimitMins": 240, "warmUpMarginMins": 20 } },
  "commands": [{ "id": "c-123", "kind": "generator.start", "status": "pending", "requestedAt": "..." }]
}
```

Derived rules:
- `acInput.source`:
  - Shore and generator share AC-in 1 through a transfer switch (confirmed), so the Cerbo always reports `shore`.
  - Show `generator` when `generator.state` is running, warm-up or cool-down; otherwise `shore`.
  - A generator started at its own panel, not through the Cerbo, will still show as shore until the feedback input (§9.2) is fixed and used.
- Temperatures in °F, matching the Cerbo's display setting. Pressure is shown only when non-null.

## 5. Controls and safety rules

| Control | API | Device action | Confirmed when | Guards |
|---|---|---|---|---|
| Generator start | `POST /api/generator/start {durationMinutes?}` | `W/.../generator/0/ManualStartTimer` (seconds, if given), then `ManualStart=1` | `generator/0/State` ∈ {1,2} within 20 s | Confirmation step. Disabled if `generator/0/Error ≠ 0` or Cerbo not online. |
| Generator stop | `POST /api/generator/stop` | `ManualStart=0` | `State` ∈ {0,3,4} within 20 s | If `runningBy ≠ manual`, the UI explains that an auto-start condition (e.g. SOC) is holding it on. Stopping then means disabling auto-start (behavior to verify on-site). |
| Fuel pump ON | `POST /api/fuel-pump/on` | publish `ON` | `pumpOn && state == MANUAL` within 3 s | Disabled if `failsafe`. **Backend sends `OFF` after 150 s** (the device latches at 240 s). The UI shows a countdown. On backend startup, if the pump is found `MANUAL` and on, send `OFF`. |
| Fuel pump OFF | `POST /api/fuel-pump/off` | publish `OFF` | `!pumpOn` within 3 s | — |
| Fuel pump AUTO | `POST /api/fuel-pump/auto` | publish `AUTO` | `manual == false` within 3 s | The UI notes this retries a fill immediately if below 30 %. |
| Circulate settings | `PATCH /api/circulate/config` | publish to `rv/circulate/config/set` (not retained) | matching `config/set/result` with `success` within 5 s | Same ranges validated client-side. Serialize edits, because results have no correlation ID. |
| Tank heat thresholds | `PATCH /api/tank-heat/config` | publish to `rv/tank-controller/config/set` | `config/set/result` within 5 s | Warn that saving briefly turns the heaters off. Enforce off ≥ on. |
| Diesel heater settings | `PATCH /api/diesel-heater/config` | publish to `rv/diesel-heater/config/set` (not retained) with a `requestId` | `config/set/result` with that `requestId` and `success` within 5 s | Same ranges validated client-side. Turning `enabled` off gets a confirmation step: nothing then protects the Minimum Temperature. |
| Diesel heater commands | `POST /api/diesel-heater/commands/{releaseOverride \| clearFaultLockout \| endHold \| setAway \| recordFuelMeasurement \| resetFuelConsumed}` | publish to `rv/diesel-heater/command` (not retained) with a `requestId` | `command/result` with that `requestId` and `success` within 35 s (the service may be mid heater command) | Confirmation step on `clearFaultLockout` (suggest checking the heater first) and `resetFuelConsumed`. `recordFuelMeasurement` asks for the depth in cm from the Aux Tank's inside bottom. |

General rules:
- Every command is pending → confirmed / failed / timed out, and the result is pushed to all clients.
- An audit log records time, client IP, command, result.
- Controls are disabled when their source is stale or offline.
- Access: LAN only, no authentication or PIN (decided). The deliberate confirmation step on each control is the only guard against accidental use.
- Deferred to later: auto-start toggle, shore current limit (`vebus/276/Ac/In/1/CurrentLimit` is writable), inverter mode.

## 6. Health and staleness

| Source | Stale after | Offline when |
|---|---|---|
| Victron | no `N/` message for 30 s (keepalive running) | connection down |
| circulate | `now - status.asOf > 150 s` | `availability == offline` or connection down |
| tank-controller | `now - status.asOf > 150 s` | `availability == offline` or connection down |
| fuel pump | no status for 15 s | connection down, or no status for 60 s |
| diesel heater | `now - status.asOf > 150 s` | `availability == offline` or connection down |
| Each Ruuvi sensor | `Connected == 0`, or no update for 10 min | — |

## 7. Project layout

```
rv-monitor/
  docs/                         plan, data maps, design prompt, topic snapshot
  src/
    RvMonitor.Server/           ASP.NET Core host (Program.cs, SignalR hub, REST endpoints, wwwroot)
      Sources/Victron/          VictronSource, topic map, enum mappers
      Sources/Circulate/
      Sources/TankHeat/
      Sources/FuelPump/
      Sources/DieselHeater/
      State/                    RvState, StateStore, change coalescing
      Commands/                 CommandService, confirmations, audit log
      History/                  (phase 7) SQLite sampler + queries
    RvMonitor.Tests/            parser/mapper tests using captured payloads, fake broker tests
  web/                          React + TS + Vite app (builds into Server/wwwroot)
  deploy/                       deploy.ps1, rv-monitor.service
```

A **mock mode** (`--mock`) replays `docs/reference/cerbo-topics-2026-09-13.json` and the captured controller payloads, plus scripted scenarios (generator running, fail-safe, sensor offline). That allows UI work off the RV LAN.

## 8. Phases

| # | Phase | Deliverables | Done when |
|---|---|---|---|
| 0 | Fix-ups | Cerbo and controller fix-ups from §9 triaged. DHCP reservations for `.50`, `.190`, `.240`, `.241`. Heater firmware commits pushed. | Fix-ups triaged; every device at a fixed address |
| 1 | UI design | Claude Design session from [claude-design-prompt.md](claude-design-prompt.md) | Overview + detail screens + control flows approved |
| 2 | Backend skeleton + Victron (read-only) | Solution scaffold, `VictronSource`, `StateStore`, SignalR hub, JSON debug page, mock mode, tests over captured payloads | Live Victron values stream to a browser on the LAN |
| 3 | Controllers (read-only) | `CirculateSource`, `TankHeatSource`, `FuelPumpSource`, `DieselHeaterSource`, health/staleness, sensor-name cross-reference | All five sources show live and correctly go stale/offline when unplugged |
| 4 | UI build | React app implementing the approved design against `RvState` (mock and live) | Desktop layout (plus phone overview) working on live data |
| 5 | Controls | Command service, generator/fuel-pump/diesel-heater/config endpoints, confirmations, audit log, fuel-pump run limit | Each control exercised on the real hardware; fail-safe guard tested |
| 6 | Deploy | `deploy.ps1` mirroring the diesel-heater one, systemd unit on `rv-server`, UI on port 80 | Reachable at `http://rv-server/`, and survives a reboot of the host and of each device |
| 7 | History and alerts | SQLite sampler, 24 h/7 d charts, alert rules (low SOC, freezing temps while protection inactive, fail-safe tripped, source offline, inverter alarms, sensor low battery) | Charts and alerts visible in the UI |

## 9. Fix-ups found on existing systems

These are independent of the dashboard, but several affect what it can show truthfully.

**Cerbo GX**
1. **Standing starter-battery alarm.** SmartShunt aux input is set to starter voltage but reads -0.01 V, so `LowStarterVoltage = 2`. Reconnect the aux lead or change the aux input setting.
2. **Generator feedback input reads "Running" while stopped.** `digitalinput/1/State = 11`, while `generator/0/State = 0`. It's probably inverted or floating. Fix it before any UI trusts it.
3. **Generator runs are recorded as shore time (expected).**
   - The generator shares AC-in 1 with shore through a transfer switch (confirmed), and that input is typed "shore".
   - So `Timers/TimeOnGenerator = 0`, even though the generator service logged about 3 h of runtime on 2026-09-11 and about 8 h on 2026-09-12.
   - The dashboard derives the real source (§4). Nothing needs to change on the Cerbo.
4. **Sensors.** Ruuvi "Diesel Heater Compartment" battery is low (2.48 V). Ruuvi "0164" is paired but not reporting.

**tank-controller**

5. **Wrong sensor (being fixed).** It followed `SensorVRMInstance: 31`, the inverter compartment Ruuvi (75.5 °F live). It's being changed to instance 33, **Tanks**. Once deployed, the dashboard's cross-reference should read "Following: Tanks".
6. **No fail-safe on sensor loss.** On a sensor failure it keeps its last temperature and holds the relay state. Consider publishing `temperatureReadAt`/`lastError` (like circulate) and turning heat on when the sensor is lost below a last-known cold reading.

**Both Pi controllers**

7. **BLE sensor instances are hard-coded.** They can change when a Ruuvi is re-paired, which would silently point at a different sensor. The dashboard's cross-reference makes this visible. A longer-term fix is choosing the sensor by name.

**heater-pump-controller**

8. **Unpushed firmware.** The flashed firmware includes the MQTT broker and fail-safe, which exist only in 2 unpushed local commits. Push them.
9. **Missing firmware safeguards and fields.** Add a manual-mode run timeout in firmware as a second layer behind the backend limit. Expose `stateSince`, `pumpOnSecs`, `attemptCount`, `uptime` and a command result topic.

**circulate**

10. **Missing commands and fields.** Add a "circulate now" command, a pause/disable (winterized) switch, and a `nextCirculationAt` field.

## 10. Decisions and open questions

**Decided (2026-09-13)**

| Topic | Decision |
|---|---|
| Host | `rv-server` at 192.168.10.190 — Ubuntu 26.04 x86-64, publish target `linux-x64`, UI on port 80 |
| Primary screen | PC form factor (desktop browser). Phone is secondary. |
| Control access | No PIN; anyone on the LAN can use controls |
| Tank heater sensor | Switching to instance 33 "Tanks" (in progress in tank-controller) |
| Generator wiring | Shares AC-in 1 with shore through a transfer switch |

**Still open**
1. **History:** are charts wanted in v1, or is phase 7 fine?

## Alternatives considered

- **Browser talks straight to the devices:** not possible (no WS/CORS), and unsafe for controls.
- **Home Assistant or Node-RED:** works, but would need MQTT integrations built for all four custom devices anyway, and gives less control over the UI and the safety logic. A custom app matches the existing .NET controllers.
- **Central Mosquitto bridging all brokers:** extra moving part. The backend connecting to five brokers is simpler, and the ESP32's broker can't be bridged cleanly (no retain or LWT).
