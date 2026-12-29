# RV Monitor — Plan

Status: draft, 2026-09-13.

## 1. Goal

A dashboard website hosted on the RV's LAN. It brings the Victron power system and the four custom controllers together on one screen, with controls where it's safe to offer them. It's viewed in a browser on a PC-sized screen.

**v1 scope**
- **Victron:** battery SOC, DC system, both PV chargers, AC loads, shore input, every temperature sensor, and manual generator start/stop.
- **Water line circulation:** status and stage settings.
- **Tank heaters:** status, on/off thresholds, and relay history.
- **Diesel heater fuel pump:** aux tank level, pump state, and ON/OFF/AUTO controls.
- **Diesel heater:** what the diesel-heater manager is doing (Minimum Temperature, Warm-up, Hold, Manual Override, Fault Lockout), the heater's own state, the Warm-up Plan, what the Heat Model has learned, the Aux Tank and fuel used, recent activity, and its settings and commands. The dashboard never commands the heater itself.
- **Everything:** per-source connection health (online / stale / offline).

**Later phases:** history charts, alerts, and the controller firmware and service improvements listed in §9.

Reference docs:
- [victron-data-map.md](victron-data-map.md): every Cerbo topic used, with enums and live samples
- [controllers-data-map.md](controllers-data-map.md): the four controllers' interfaces, payloads and quirks
- [claude-design-prompt.md](claude-design-prompt.md) and [claude-design-prompt-diesel-heater.md](claude-design-prompt-diesel-heater.md): the briefs the UI was designed from
- [design_handoff_rv_dashboard/](design_handoff_rv_dashboard/README.md): the approved design — every screen and state, with its tokens and vocabulary
- [reference/cerbo-topics-2026-09-13.json](reference/cerbo-topics-2026-09-13.json): full Cerbo topic snapshot, usable as mock data
- The manager's own docs: [hln-diesel-controller CONTEXT.md](../../hln-diesel-controller/CONTEXT.md) for the domain terms, [its PLAN.md](../../hln-diesel-controller/docs/PLAN.md) for how it decides

## 2. What the investigation found

| Source | How we talk to it | Notes |
|---|---|---|
| Cerbo GX `192.168.10.100` | MQTT 1883 (dbus-flashmq), portal `0123456789ab` | Needs a keepalive every < 60 s. Writes go to `W/` topics. No auth. |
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
      spa["Angular UI (static files)"]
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
  - `DieselHeaterSource`: MQTT on `rv/diesel-heater/#`, connecting to `127.0.0.1:1883` because that service shares the rv-monitor host.
    - Merges two retained topics into `RvState.dieselHeater`: `status` (everything the manager sees and is doing) and `config` (the settings). The status carries no settings, so a client reading only `status` would show none.
    - Keeps the last 50 `events` for the UI's recent-activity list and backfills them at startup, because `events` isn't retained: after a restart the list would otherwise be empty until the next thing happened.
    - Correlates `config/set` and `command` results by `requestId`.
- **State store:** a single normalized `RvState` (§4). It coalesces changes and pushes to clients at most 2 Hz over SignalR. New clients get a full snapshot, then deltas.
- **Command service:** REST endpoints (§5).
  - Every command gets an ID and a pending state, and is confirmed by the resulting state change (or times out).
  - All commands are written to an audit log.
  - Controls are refused when their source is stale or offline.
- **Cross-referencing:** maps each controller's `SensorVRMInstance` to the Cerbo sensor `CustomName`, so the UI can show "Following: Tanks". That makes a mis-set sensor visible.
- **History** (phase 7): SQLite with 1-minute samples of SOC, battery V/A, PV W, AC/DC loads, temps and relay states. Keeps 90 days.

### Working with the diesel heater manager

It is a peer service, not a device: it already does the deciding, keeps its own history, and is the only thing allowed to command the heater. rv-monitor is a window onto it, plus a way to change its settings.

- **Never command the heater.** The manager treats any change it didn't make as a Manual Override and stands down until midnight, so a second controller would fight it and silently drop freeze protection with it. Everything goes through `config/set` and `command`.
- **Distinct client IDs.** The manager connects as `diesel-heater-<machine>` (its own broker), `diesel-heater-cerbo-<machine>` and `diesel-heater-pump-<machine>`. rv-monitor's clients are `rv-monitor-<source>-<machine>`: a collision would disconnect the manager from the Cerbo or the pump, which is a heating failure, not a dashboard one.
- **Both services read the Cerbo and the pump ESP32.** Two keepalives to the Cerbo are harmless — each connection gets its own republish. The ESP32's broker then has two subscribers; it allows 1 KB messages and 64-character client IDs.
- **A result that never arrives means *unknown*, not *failed*.** `config/set/result` and `command/result` go out at QoS 0 and aren't retained, so one can be lost. On a timeout, re-read the retained `config` and `status` before telling the user anything.
- **Commands answer at different speeds.** `recordFuelMeasurement` and `resetFuelConsumed` are answered at once; `releaseOverride`, `clearFaultLockout`, `endHold` and `setAway` go through the control loop, which may be mid heater command, and the manager gives up on them after 30 s.
- **Never publish a retained request.** A retained `config/set` or `command` is refused and cleared — it would otherwise re-run every time the manager reconnects.
- **Whose number wins.** The manager also publishes `batterySoc` and `fuel.senderLevelPct`, which rv-monitor has first-hand from the Cerbo and the ESP32. The dashboard shows its own for those, and the manager's only for what it alone knows: Fuel Depth, Aux Tank gallons, Fuel Consumed, the Fuel Calibration and the learned fuel-use factor.
- **A manual fill changes what the manager does.** Running the fuel pump from the dashboard appears there as `pumping`; a refill ends Rationing, and latching the fail-safe starts it.
- **Its history.** The manager keeps 1-minute samples and every event forever in SQLite at `/var/lib/diesel-heater/diesel-heater.db` (WAL, `PRAGMA user_version = 1`), on the same box. rv-monitor samples the heater section itself like every other source, and opens that file **read-only** for one purpose: backfilling recent events at startup. Check `user_version` first and carry on without the backfill if it isn't 1 or the file isn't there — the dashboard must never be the reason the manager can't write. SQLite can't open a WAL database truly read-only either: it still needs write access to the `-shm` and `-wal` files beside it, which running rv-monitor as `bg`, the manager's own user, gives it.

### Tech stack

Chosen to match the existing controller repos.

| Layer | Choice | Why |
|---|---|---|
| Backend | .NET 10, ASP.NET Core minimal API, SignalR | Same as tank-controller. SignalR gives realtime push with reconnect. |
| MQTT | MQTTnet 5.2 | Already used in both Pi controllers. It supports 3.1.1 for the ESP32. |
| Logging | NLog → journald | Same as the controllers |
| History | SQLite (`Microsoft.Data.Sqlite`) | Single file, no server, fine for 1-min samples |
| Frontend | Angular 22 (standalone components, signals), `@microsoft/signalr` | The owner's choice. The design handoff is framework-neutral, so its tokens, geometry and copy carry over unchanged. Built into `wwwroot`. |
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
- Serve the UI on **port 80**. The service runs as `bg`, so the unit needs `AmbientCapabilities=CAP_NET_BIND_SERVICE`. It also has `CAP_NET_RAW`, to ping the Emporia energy monitor.
- The server clock is UTC. The UI renders times in **Mountain Time**, not the browser's zone: the manager's Wake Target and Override Limit are Mountain wherever the RV is, and the design uses Mountain throughout, so mixing zones would mislead.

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
  // Mirrors the manager's status and config topics field for field (controllers-data-map.md §4)
  "dieselHeater": { "enabled": true, "away": false, "activity": "minimum", "activitySince": "...", "rationing": false,
                    "cabin": { "temperatureF": 72.5, "source": "ruuvi" },   // ruuvi | panel | unavailable
                    "outsideTemperatureF": 53.7, "intakeTemperatureF": 59.0, "panelTemperatureF": 68.0,
                    "heater": { "reachable": true, "on": false, "runState": "stopped", "heatLevel": 1, "mode": "manual",
                                "faultCode": 99, "lastFaultCode": 32, "supplyVoltage": 13.6 },
                    "warmUpPlan": { "wakeAt": "...", "targetF": 67, "reachBy": "...", "startAt": "...", "heatLevelCap": 4,
                                    "levels": [{ "from": "...", "heatLevel": 4 }], "estimatedFuelGal": 0.107,
                                    "extraLearningMargin": true, "reachable": true },
                    "hold": null, "manualOverride": null, "faults": { "retriesUsed": 0, "nextRetryAt": null },
                    "fuel": { "senderLevelPct": 78.2, "transferPumpState": "idle", "transferPumpKnown": true,
                              "fuelDepthCm": null, "auxTankGal": null, "fuelConsumedGal": 0.0,
                              "fuelConsumedSince": "...", "calibrationPoints": 1, "fuelUseFactor": 1.0 },
                    "heatModel": { "warmUpsLearned": 0, "fittedAt": null, "minutesLearned": 2, "lossPerMinute": 0.0041,
                                   "gainPerMinuteF": [0.1, 0.18, 0.27, 0.35], "startDelayMins": 3.0 },
                    "clockSynchronized": true, "lastError": null, "lastErrorAt": null,
                    "settings": { "minimumTemperatureF": 45, "hysteresisF": 5, "faultRetries": 3,
                                  "wakeTarget": { "time": "07:30", "temperatureF": 67 }, "holdLimitMins": 240, "warmUpMarginMins": 20 },
                    "recentEvents": [{ "at": "...", "type": "heaterCommanded", "on": true, "heatLevel": 4 }] },
  "commands": [{ "id": "c-123", "kind": "generator.start", "status": "pending", "requestedAt": "..." }]
}
```

Derived rules:
- `acInput.source`:
  - Shore and generator share AC-in 1 through a transfer switch (confirmed), so the Cerbo always reports `shore`.
  - Show `generator` when `generator.state` is running, warm-up or cool-down; otherwise `shore`.
  - A generator started at its own panel, not through the Cerbo, will still show as shore until the feedback input (§9.2) is fixed and used.
- Temperatures in °F, matching the Cerbo's display setting. Pressure is shown only when non-null.
- Diesel heater — what "absent" means, since most of its nulls are "not yet" rather than a fault:
  - `activity` is null until the manager's first decision, and the whole `heater` block is null until the heater has either answered or been found unreachable.
  - `warmUpPlan` is null while Away, while Rationing, while the Cabin is being held at the target, and before the clock is synchronized. `reachable: false` means even the earliest allowed start (8 h ahead) falls short.
  - `fuel.fuelDepthCm` and `fuel.auxTankGal` are null until the Fuel Calibration has points either side of the current Sender Level, so a new install shows no Aux Tank gallons.
  - `warmUpPlan.extraLearningMargin` is true while `heatModel.warmUpsLearned` is under 5: the plan then starts an hour earlier than the model says it needs to. Trust the flag rather than recomputing the rule.
  - `heater.faultCode` 99 means no fault; any other number is one.
  - `lastError` is cleared by the next command the heater accepts, so a non-null value is current.
  - `batterySoc` isn't mirrored: SOC comes from the Victron source.
  - Contract times are UTC and rendered Mountain; `settings.wakeTarget.time` is already a Mountain `HH:mm`, and a Manual Override's `endsAt` is the next Mountain midnight.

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
| Tank heater override | `POST /api/tank-heat/override {mode, minutes}` | publish to `rv/tank-controller/override/set` (not retained) with a `requestId` | `override/set/result` with that `requestId` within 5 s; if lost, the re-read retained status showing the new override | `mode` on / off / auto, `minutes` 1–720 unless auto. "Off" says the 33 °F floor still ends it. A standing "off" is a warning in the alert strip. See [the contract](wall-panel-controls-contract.md) §1. |
| Diesel heater settings | `PATCH /api/diesel-heater/config` | publish to `rv/diesel-heater/config/set` (not retained) with a `requestId` | `config/set/result` with that `requestId` and `success` within 5 s | Same ranges validated client-side, including the Wake Target floor (`minimumTemperatureF + hysteresisF`, at most 80 °F), which moves as those two change. Turning `enabled` off gets a confirmation step: nothing then protects the Minimum Temperature. Adopt the `config` in the result rather than waiting for the retained topic. |
| Diesel heater commands | `POST /api/diesel-heater/commands/{releaseOverride \| clearFaultLockout \| endHold \| setAway \| recordFuelMeasurement \| resetFuelConsumed}` | publish to `rv/diesel-heater/command` (not retained) with a `requestId` | `command/result` with that `requestId` and `success` within 35 s (the service may be mid heater command) | Confirmation step on `clearFaultLockout` (suggest checking the heater first), `resetFuelConsumed`, and `setAway` on (it ends any Warm-up or Hold). `recordFuelMeasurement` asks for the depth in cm from the Aux Tank's inside bottom: above 0 and at most 24, refused while the Transfer Pump is filling or unknown, or when the last minute carried fewer than 10 Sender Level reports. A command that doesn't apply (no Hold to end) fails with a message — show it. |
| Heater User Control | `POST /api/diesel-heater/command` with `setHeater {on, heatLevel, minutes}` or `releaseUserControl` | publish to `rv/diesel-heater/command` (not retained) with a `requestId` | `command/result` with that `requestId` within 35 s; if lost, the re-read retained status showing the change in `userControl` | `heatLevel` 1–4 when on, `minutes` 1–720. Not offered in Fault Lockout or while disabled, and only "off" while Rationing. Held off is a warning in the alert strip. See [the contract](wall-panel-controls-contract.md) §2. |

General rules:
- Every command is pending → confirmed / failed / timed out, and the result is pushed to all clients. For the diesel heater a timeout means *unknown*, not failed (§3): its results are QoS 0.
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
| Emporia energy monitor | — | no answer to a ping for 3 min |
| Each Ruuvi sensor | `Connected == 0`, or no update for 10 min | — |

Three further diesel heater conditions are shown but aren't source health: `heater.reachable == false` (the manager can't reach the heater's WiFi controller, so every heater field is a last reading and must look like one), `clockSynchronized == false` (Warm-ups and Holds are waiting for the clock; the Minimum Temperature is still protected), and `cabin.source` of `panel` or `unavailable` (the Cabin Ruuvi has dropped out). When the manager itself is stale or offline, **nothing is controlling the heater and there is no fallback** — say so, and disable every heater control; the owner takes over in the heater's own phone app.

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
  web/                          Angular 22 app (builds into Server/wwwroot)
  deploy/                       deploy.ps1, rv-monitor.service
```

A **mock mode** (`--mock`) replays `docs/reference/cerbo-topics-2026-09-13.json` and the captured controller payloads, plus scripted scenarios (generator running, fail-safe, sensor offline). That allows UI work off the RV LAN. The diesel heater's thirteen designed states (Warm-up, Hold, Manual Override, Fault Lockout and the retry before it, heater unreachable, manager stale, Away, Rationing, Disabled, clock unsynchronized, unreachable target, refused command) are scripted there too: most of them can't be produced on demand on the real RV, and every one has a designed treatment.

## 8. Phases

| # | Phase | Deliverables | Done when |
|---|---|---|---|
| 0 | Fix-ups | Cerbo and controller fix-ups from §9 triaged. DHCP reservations for `.50`, `.190`, `.240`, `.241`. Heater firmware commits pushed. | Fix-ups triaged; every device at a fixed address |
| 1 | UI design | Claude Design session from [claude-design-prompt.md](claude-design-prompt.md) and [claude-design-prompt-diesel-heater.md](claude-design-prompt-diesel-heater.md) | **Done:** nine screens, every state and control flow, handed off in [design_handoff_rv_dashboard/](design_handoff_rv_dashboard/README.md) |
| 2 | Backend skeleton + Victron (read-only) | Solution scaffold, `VictronSource`, `StateStore`, SignalR hub, JSON debug page, mock mode, tests over captured payloads | Live Victron values stream to a browser on the LAN |
| 3 | Controllers (read-only) | `CirculateSource`, `TankHeatSource`, `FuelPumpSource`, `DieselHeaterSource` (status + config merge, recent-event buffer, startup backfill), health/staleness, sensor-name cross-reference | All five sources show live and correctly go stale/offline when unplugged |
| 4 | UI build | Angular app implementing the approved design against `RvState` (mock and live). Build order in [DEV-PLAN.md](DEV-PLAN.md) | Desktop layout (plus phone overview) working on live data |
| 5 | Controls | Command service, generator/fuel-pump/diesel-heater/config endpoints, confirmations, audit log, fuel-pump run limit | Each control exercised on the real hardware; fail-safe guard tested; every heater setting and command answered by the manager, including a refusal and a lost result |
| 6 | Deploy | `deploy.ps1` mirroring the diesel-heater one, systemd unit on `rv-server`, UI on port 80 | Reachable at `http://rv-server/`, and survives a reboot of the host and of each device |
| 7 | History and alerts | SQLite sampler, 24 h/7 d charts, alert rules (low SOC, freezing temps while protection inactive, fail-safe tripped, source offline, inverter alarms, sensor low battery, Manual Override, Fault Lockout, Rationing, heater manager disabled, heater unreachable) | Charts and alerts visible in the UI |

**Where it stands (2026-09-16).** Phase 1 is done: [design_handoff_rv_dashboard/](design_handoff_rv_dashboard/README.md) carries nine screens with every state and control flow, the Diesel heater screen among them. The heater manager is deployed on `rv-server` and running its first nights with control enabled, so phase 3 has something live to read. Nothing in `src/` exists yet; phase 2 is next. Before it, capture a live `status`, a `config` and a handful of `events` from `rv/diesel-heater` into `docs/reference/`, as the Cerbo snapshot was — mock mode and the parser tests both need them.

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

8. ~~**Unpushed firmware.**~~ Resolved: the 2 commits carrying the MQTT broker and fail-safe are on `origin/main`, so GitHub matches what's flashed.
9. **Missing firmware safeguards and fields.** Add a manual-mode run timeout in firmware as a second layer behind the backend limit. Expose `stateSince`, `pumpOnSecs`, `attemptCount`, `uptime` and a command result topic.

**circulate**

10. **Missing commands and fields.** Add a "circulate now" command, a pause/disable (winterized) switch, and a `nextCirculationAt` field.

**diesel-heater manager**

11. **Events aren't retained and carry no id or sequence.** A dashboard restart loses the recent-activity list, and a dropped event can't be told from a quiet night. rv-monitor backfills from the manager's database (§3); an `id` on each event, or a small retained "last N events" topic, would remove that coupling.
12. **No query interface for its history.** A year of 1-minute samples is reachable only by opening its file. If the dashboard ever charts Warm-up outcomes or how the Heat Model has settled, an HTTP or MQTT query on the manager is the cleaner seam.
13. **Heater Fault detection still rests on an assumption** about what the heater reports on a failed start (its PLAN §13, open question 1). Until that test is run at the heater, a failed start that leaves no fault code is read as a **Manual Override**, which pauses all protection until midnight. Both states should be worded as what was observed, not as a diagnosis.
14. **Control is new.** It went live on 2026-09-15 and hasn't yet run a night the dashboard could watch. Expect real values the fakes never produced, and treat the first weeks of heater fields as unverified.
15. **A Cerbo reboot can freeze the manager's Cabin reading** (its own Phase 1 review follow-up): only the 10-minute per-tag rule applies there today. rv-monitor reads the same Ruuvis directly, so a disagreement between `dieselHeater.cabin.temperatureF` and the Cerbo's Cabin sensor is worth surfacing rather than smoothing over.

## 10. Decisions and open questions

**Decided (2026-09-13)**

| Topic | Decision |
|---|---|
| Host | `rv-server` at 192.168.10.190 — Ubuntu 26.04 x86-64, publish target `linux-x64`, UI on port 80 |
| Primary screen | PC form factor (desktop browser). Phone is secondary. |
| Control access | No PIN; anyone on the LAN can use controls |
| Tank heater sensor | Switching to instance 33 "Tanks" (in progress in tank-controller) |
| Generator wiring | Shares AC-in 1 with shore through a transfer switch |
| Diesel heater | The dashboard never commands the heater; everything goes through the manager's `config/set` and `command` (2026-09-16) |
| Heater history | rv-monitor samples the heater section itself; the manager's database is opened read-only only to backfill recent events (2026-09-16) |
| Times | Mountain Time throughout the UI, matching the manager's settings and the design (2026-09-16) |

**Still open**
1. **History:** are charts wanted in v1, or is phase 7 fine?
2. **The manager's deeper history:** does the dashboard want Warm-up outcomes and the Heat Model's fit over time? If so, the manager should grow a query interface rather than rv-monitor reading its database file for more than an event backfill.

## Alternatives considered

- **Browser talks straight to the devices:** not possible (no WS/CORS), and unsafe for controls.
- **Home Assistant or Node-RED:** works, but would need MQTT integrations built for all four custom devices anyway, and gives less control over the UI and the safety logic. A custom app matches the existing .NET controllers.
- **Central Mosquitto bridging all brokers:** extra moving part. The backend connecting to five brokers is simpler, and the ESP32's broker can't be bridged cleanly (no retain or LWT).
