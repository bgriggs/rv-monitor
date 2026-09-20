# Custom Controllers — Data Map

Compiled 2026-09-13 from the source repos plus a live, read-only probe of each device. For the Victron Cerbo, see [victron-data-map.md](victron-data-map.md).

## Network inventory

| System | Repo | Host / IP | Hardware | Interfaces | Auth |
|---|---|---|---|---|---|
| Victron Cerbo GX | — | `192.168.10.100` | Cerbo GX, Venus OS 3.70 | MQTT 1883, MQTT-WS 9001, Modbus TCP 502 | none |
| Water line circulation | `C:\code\rv-circulate-water` | `circulate` → `192.168.10.50` | Raspberry Pi, .NET 8, solenoid relay on GPIO26 | Local Mosquitto 1883 (MQTT 5 client) | none |
| Tank heaters | `C:\code\tank-controller` | `tank-controller` → `192.168.10.241` | Raspberry Pi 4, .NET 10, relay on GPIO26 | Local Mosquitto 1883, HTTP 80 | none |
| Diesel heater fuel pump | `C:\code\heater-pump-controller` | `heater-controller` → `192.168.10.240` (DHCP) | ESP32, Arduino | Built-in PicoMQTT **broker** 1883 (3.1.1 only), HTTP 80, mDNS | none |
| Diesel heater manager | `C:\code\hln-diesel-controller` | `rv-server` → `192.168.10.190` (Ubuntu 26.04 x86-64) | .NET 10 systemd service; drives the HLN heater's Tuya WiFi controller `192.168.10.35` over the LAN | Local Mosquitto 1883 (MQTT 5 client) | none |

None of the brokers has a WebSocket listener except the Cerbo's, and no HTTP endpoint sends CORS headers. **A browser cannot talk to these devices directly, so a backend is required.**

Both Pi controllers read their temperature from the Cerbo over Modbus TCP, using a hard-coded BLE sensor VRM instance:

| Controller | Setting | Instance | Cerbo sensor name | Live check (2026-09-14 03:28Z) |
|---|---|---|---|---|
| circulate | `SensorVRMInstance` | 34 | **Outside** | controller 66.54 °F = Cerbo 66.50 °F ✔ |
| tank-controller | `SensorVRMInstance` | 31 | **InvCompart** ⚠ | controller 75.54 °F = Cerbo 75.51 °F |

⚠ Instance 31 is the inverter compartment Ruuvi, which wasn't intended. tank-controller is being changed to use instance **33 ("Tanks")**.

---

## 1. Water line circulation (`rv/circulate`)

Periodically opens a solenoid so water flows from the water line back to the tank, which keeps the lines from freezing. It uses two cold-weather stages. Nothing checks whether water actually flows; the relay state is the commanded state only.

**Broker:** `192.168.10.50:1883`, anonymous. The device uses MQTT 5 with client ID `circulate-water-<machine>`, so the dashboard must use a different client ID.

| Topic | Dir | Retained | Payload |
|---|---|---|---|
| `rv/circulate/availability` | device → | yes (LWT) | `online` / `offline` |
| `rv/circulate/status` | device → | yes | status JSON (camelCase), sent on each change and at least every 60 s |
| `rv/circulate/config` | device → | yes | config JSON (**PascalCase**) |
| `rv/circulate/config/set` | → device | **must not** be retained | partial config JSON |
| `rv/circulate/config/set/result` | device → | no, QoS 0 | `{"success","errors":[],"config":{...}}` (no correlation ID) |

**Live status (captured):**
```json
{"asOf":"2026-09-14T03:25:36.3801588Z","startedAt":"2026-09-14T02:29:33.8926888Z","currentTemperatureF":66.578,"temperatureReadAt":"2026-09-14T03:25:36.3799778Z","activeStage":null,"solenoidIsOpen":false,"lastCirculationAt":null,"lastCirculationDurationSecs":null,"lastError":null,"lastErrorAt":null}
```

**Live config (captured):**
```json
{"Stage1":{"TempThresholdF":36,"CirculateFrequencyMins":20,"CirculateDurationSecs":10},"Stage2":{"TempThresholdF":18,"CirculateFrequencyMins":10,"CirculateDurationSecs":15},"CerboIP":"192.168.10.100","SensorVRMInstance":34,"TempCheckFrequencySecs":60}
```

**Editable settings:** `StageN.TempThresholdF` (-60 to 120), `StageN.CirculateFrequencyMins` (1 to 1440), `StageN.CirculateDurationSecs` (1 to 600), `CerboIP`, `SensorVRMInstance` (0 to 255), `TempCheckFrequencySecs` (5 to 300). All values must be whole numbers. An edit applies all-or-nothing. Stages can be edited but not added or removed. Changes take effect on the next check, with no restart.

**Logic:** the coldest stage whose threshold is ≥ the current temperature is active. A circulation runs when more than `CirculateFrequencyMins` has passed since the last one. The timer starts at process start and is not saved.

**Dashboard notes**
- There is no "circulate now", pause or disable command.
- There is no next-circulation time. Estimate it as `(lastCirculationAt ?? startedAt) + activeStage.CirculateFrequencyMins`.
- `lastError` is never cleared. Treat it as current only when `lastErrorAt >= temperatureReadAt`.
- **Stale** if `now - asOf > 150 s`. **Offline** if `availability == offline`.
- The temperature doesn't update while the valve is open (up to 600 s).

---

## 2. Tank heaters (`rv/tank-controller`)

Turns the tank heater relay on at or below `TempThresholdDegF` and off above `TempThresholdOffDegF`. It checks every 60 s.

**Broker:** `192.168.10.241:1883`, anonymous. **HTTP:** `http://192.168.10.241/api/status` (no CORS).

| Topic | Dir | Retained | Payload |
|---|---|---|---|
| `rv/tank-controller/availability` | device → | yes (LWT) | `online` / `offline` |
| `rv/tank-controller/status` | device → | yes | status JSON, sent after each read (60 s) and on each relay change |
| `rv/tank-controller/config` | device → | yes | `{"TempThresholdDegF":34,"TempThresholdOffDegF":34.5}` |
| `rv/tank-controller/config/set` | → device | must not be retained | partial JSON |
| `rv/tank-controller/config/set/result` | device → | no, QoS 0 | `{"success","errors","config"}` |

**Live status (captured):**
```json
{"asOf":"2026-09-14T03:25:51.806889Z","currentTemperatureF":75.542,"relayIsOn":false,"relayChangedAt":"2026-09-14T03:02:51.4992567Z","monthlyOnHours":0,"monthlyOnPercent":0}
```

**HTTP `/api/status`** returns the same data plus `recentEvents[]`: up to 100 `{timestamp, isOn, temperatureF}` entries, newest first. Poll it every 60 s or on relay change to get the event history.

**Editable settings:** `TempThresholdDegF`, `TempThresholdOffDegF`. Both are numbers from -40 to 120, and off must be ≥ on. **Every edit restarts the control loop, which turns the heaters off briefly.** They come back on at the next read if it's still cold.

**Dashboard notes**
- `monthlyOn*` is a rolling 30-day window, not a calendar month.
- `currentTemperatureF` **keeps its last good value when the sensor fails**. There is no read timestamp or error field. On a sensor failure the relay also *holds its last state*, with no fail-safe.
- There's no manual on/off.
- **Stale** if `now - asOf > 150 s`. **Offline** if `availability == offline`.

---

## 3. Diesel heater fuel pump (`heater-controller`)

Keeps the diesel heater's auxiliary tank full by pumping from the main tank. The name is misleading: this is the *fuel transfer pump*, not a water/heat pump.

**Broker:** the ESP32 runs its own broker, `192.168.10.240:1883`.
- **MQTT 3.1.1 only.** MQTT 5 clients get disconnected.
- No retain, no LWT, QoS 0 only.
- Messages are limited to 1024 bytes and client IDs to 64 characters.

**HTTP:** `http://192.168.10.240/status` and `/toggle` (GET changes state; no CORS).

| Topic | Dir | Payload |
|---|---|---|
| `heater-controller/status` | device → | status JSON every 1 s, plus immediately on a state change |
| `heater-controller/command` | → device | `ON` / `OFF` / `TOGGLE` / `AUTO` (plain text). **No acknowledgment**; confirm from the next status. |

**Live status (captured):**
```json
{"fuelLevel":91.5,"voltage":0.254,"pumpOn":false,"state":"IDLE","manual":false,"failsafe":false}
```

| Field | Meaning |
|---|---|
| `fuelLevel` | aux tank %, 0 to 100, one raw sample per second. It is noisy: ±0.5 % seen in 6 s, so smooth it in the UI. |
| `voltage` | derived from the clamped %, **not measured** |
| `pumpOn` | relay output pin level (commanded, not measured) |
| `state` | `IDLE`, `PUMPING`, `SHORT_WAIT` (1 h retry wait), `LONG_WAIT` (6 h retry waits, repeating), `MANUAL`, `FAILSAFE` |
| `manual` | manual override active (held in RAM, cleared on reboot) |
| `failsafe` | **latched**; set when the relay has been on ≥ 4 min. Cleared **only by a power cycle**. |

**Auto logic** (compile-time constants): start below 30 %, stop at ≥ 90 % or after 3 min. After an unsuccessful fill it waits 1 h, then waits 6 h at a time, forever. Sending `AUTO` resets the attempt count, cancels any wait and retries immediately.

**⚠ Safety:** manual `ON` has no timeout and no full-tank stop. Leaving it on 4 min latches the fail-safe, and someone has to power-cycle the ESP32 by hand. **The dashboard backend must enforce a manual run limit** (proposed 150 s) and send `OFF` itself.

**Dashboard notes**
- There are no timestamps, uptime, time-in-state, attempt count or next-retry time. The backend has to derive time-in-state from status transitions.
- Offline detection is by silence only. Treat it as **stale** if there's no status for 15 s (the device can stall about 10 s).
- The broker forwards any client's publishes, so anything on the LAN could spoof `heater-controller/status`.
- Firmware: live device includes the MQTT broker and `failsafe` field, which exist only in the 2 **unpushed** local commits (`2129103`, `4eb5bb9`). Push them so GitHub matches what's flashed.
- The diesel heater manager (§4) also reads this status, for Rationing and fuel learning. A manual fill from the dashboard shows there as `pumping`, and a fail-safe latch starts Rationing.

---

## 4. Diesel heater manager (`rv/diesel-heater`)

Runs the HLN Aerolyn 4000 diesel heater overnight. It keeps the Cabin above a Minimum Temperature, has it at a daily Wake Target temperature by a chosen time, and learns a Heat Model to use the least fuel. The contract below is from `hln-diesel-controller` [docs/PLAN.md §4](../../hln-diesel-controller/docs/PLAN.md), and the terms (Cabin, Wake Target, Hold, Manual Override, Fault Lockout, Rationing, Sender Level, Fuel Depth…) are defined in its CONTEXT.md.

**The dashboard never talks to the heater's Tuya controller.** The service commands the heater itself and treats any change it didn't make as a Manual Override, so a second controller would fight it. Every heater control goes through the topics below.

**Broker:** Mosquitto on `rv-server:1883`, anonymous, installed alongside the service. rv-monitor shares that host, so it connects on `127.0.0.1`. The service's client IDs are `diesel-heater-<machine>` here, `diesel-heater-cerbo-<machine>` on the Cerbo and `diesel-heater-pump-<machine>` on the pump ESP32 (§3). The dashboard must differ from all three: a collision knocks the service off whichever broker it collides on, and two of those are how it heats the RV.

| Topic | Dir | Retained | QoS | Payload |
|---|---|---|---|---|
| `rv/diesel-heater/availability` | device → | yes (LWT) | 1 | `online` / `offline` |
| `rv/diesel-heater/status` | device → | yes | 1 | status JSON (camelCase), on change (at most 1/s) and at least every 60 s |
| `rv/diesel-heater/config` | device → | yes | 1 | settings JSON (camelCase) |
| `rv/diesel-heater/config/set` | → device | **must not** be retained | 1 | partial settings JSON plus optional `requestId`; all-or-nothing |
| `rv/diesel-heater/config/set/result` | device → | no | 0 | `{"requestId","success","errors":[],"config":{…}}` |
| `rv/diesel-heater/command` | → device | **must not** be retained | 1 | `{"requestId","command":"…", …arguments}` |
| `rv/diesel-heater/command/result` | device → | no | 0 | `{"requestId","success","error"}` |
| `rv/diesel-heater/events` | device → | no | 1 | `{"at","type", …}` |

A retained `config/set` or `command` left on the broker is refused and cleared when the service reconnects. Temperatures are °F, fuel is US gallons, depth is cm, and times are ISO-8601 UTC; times of day in settings are Mountain Time `HH:mm`, wherever the RV is.

**Status (shape):**
```jsonc
{
  "asOf": "2026-09-15T12:02:00Z",
  "enabled": true,
  "away": false,
  "activity": "warmUp",            // minimum | warmUp | hold | manualOverride | faultLockout | disabled
  "activitySince": "2026-09-15T11:41:00Z",
  "rationing": false,
  "cabin": { "temperatureF": 61.8, "source": "ruuvi" },   // ruuvi | panel | unavailable
  "outsideTemperatureF": 24.1, "intakeTemperatureF": 58.0, "panelTemperatureF": 60.8,
  "heater": { "reachable": true, "on": true, "runState": "heating", "heatLevel": 4, "mode": "manual",
              "faultCode": 99, "lastFaultCode": 32, "supplyVoltage": 13.4 },
  "warmUpPlan": { "wakeAt": "…", "targetF": 67, "reachBy": "…", "startAt": "…", "heatLevelCap": 4,
                  "levels": [{ "from": "…", "heatLevel": 4 }], "estimatedFuelGal": 0.12,
                  "extraLearningMargin": true, "reachable": true },
  "hold": null,                    // { "startedAt", "endsAt" } during a Hold
  "manualOverride": null,          // { "startedAt", "endsAt" }
  "faults": { "retriesUsed": 0, "nextRetryAt": null },
  "fuel": { "senderLevelPct": 88.2, "transferPumpState": "idle", "transferPumpKnown": true,
            "fuelDepthCm": 15.1, "auxTankGal": 0.91, "fuelDepthExtrapolated": false,
            "fuelConsumedGal": 3.42,
            "fuelConsumedSince": "…", "calibrationPoints": 2, "fuelUseFactor": 1.0 },
  "batterySoc": 99.7,
  "heatModel": { "warmUpsLearned": 3, "fittedAt": "…", "minutesLearned": 4210, "lossPerMinute": 0.0041,
                 "gainPerMinuteF": [0.1, 0.18, 0.27, 0.35], "startDelayMins": 3.0 },
  "clockSynchronized": true,       // false while Warm-ups and Holds wait for the Pi's clock to be set
  "lastError": null, "lastErrorAt": null
}
```

`warmUpPlan` is null while Away, while Rationing, while the Cabin is being held at the target, or before the clock is synchronized. `heatLevelCap` is the highest Heat Level the Warm-up uses; `reachable` false means even starting as early as allowed (8 h ahead) can't make it.

**Settings (`config`, defaults):** `enabled` true, `minimumTemperatureF` 45 (35–70), `hysteresisF` 5 (1–10), `faultRetries` 3 (0–3), `wakeTarget` `{"time":"07:30","temperatureF":67}` (temperature from minimum + hysteresis to 80), `holdLimitMins` 240 (15–720), `warmUpMarginMins` 20 (0–120).

**Commands:**

| Command | Arguments | Effect |
|---|---|---|
| `releaseOverride` | — | Ends a Manual Override; the service takes the heater over as it finds it |
| `clearFaultLockout` | — | Ends a Fault Lockout with a fresh set of Fault Retries |
| `endHold` | — | Ends the current Hold |
| `setAway` | `{"away": bool}` | Away protects only the Minimum Temperature; turning it on ends any Warm-up or Hold |
| `recordFuelMeasurement` | `{"fuelDepthCm": number}` | Adds a Fuel Calibration point: Fuel Depth measured from the Aux Tank's inside bottom, paired with the last minute's mean Sender Level. The depth must be above 0 and at most 23.5 cm (the tank is 24.1 cm outside, 23.5 cm inside). Refused while the Transfer Pump is filling or unknown, if it ran at all in the last minute, or if that minute carried fewer than 10 Sender Level reports. |
| `resetFuelConsumed` | — | Starts a new Fuel Consumed count |

A command that doesn't apply (no override to release, no Hold to end) fails with an `error` rather than doing nothing silently.

**Events:** every event carries `cabinTemperatureF`, the Cabin Temperature when it happened (absent when no sensor could
give one), alongside its own fields: `heaterCommanded` (on, heatLevel), `manualOverrideStarted` (change: switchedOn / switchedOff / heatLevel / mode), `manualOverrideEnded` (reason: user / midnight), `heaterFault` (runState, faultCode, lastFaultCode), `faultRetry` (retry), `faultLockout`, `faultLockoutCleared`, `rationingStarted` (transferPumpState), `rationingEnded` (reason), `warmUpStarted` (plan), `warmUpReached` (reachedAt, wakeAt, onTime, learned; also sent late, during the Hold), `warmUpEnded` (reason: away / rationing / wakeTargetChanged / clockUnsynchronized), `holdStarted` (endsAt), `holdEnded` (reason: user / limit / away / rationing / clockUnsynchronized), `awayChanged` (away), `heaterUnreachable`, `heaterReachable`, `cabinSourceChanged` (source), `fuelMeasurementRecorded`, `fuelConsumedReset`, `settingsChanged` (changed), `enabledChanged` (enabled).

**Dashboard notes**
- **Stale** if `now - status.asOf > 150 s`. **Offline** if `availability == offline`. When the service is down nothing controls the heater: the user takes over in the Smart Life app (by design, no fallback).
- The status carries **no settings**: they are on the retained `config` topic, and a client needs both.
- Both result topics go out at **QoS 0** and aren't retained, so a result can be lost. A missing one means the outcome is **unknown**, not failed — re-read the retained `config` and `status` before saying anything to the user. The `config/set/result` carries the settings in force afterwards, so there's no need to wait for the retained topic.
- `recordFuelMeasurement` and `resetFuelConsumed` are answered at once. The other four go through the control loop, which may be mid heater command; the service gives up on one after **30 s** and answers `success: false`.
- **Its history** is SQLite at `/var/lib/diesel-heater/diesel-heater.db` (WAL, `PRAGMA user_version = 1`): table `samples`, one row a minute of every input, and table `events`, every event with an `id`, both kept forever and spelled as the status and events spell them. Since `events` isn't retained on the broker, this is the only way to show recent activity after a dashboard restart. Open it **read-only**, and do without it if the version isn't 1.
- A **Manual Override** (someone used the heater's own controls or the app) pauses all control, including the Minimum Temperature, until midnight Mountain Time or `releaseOverride`. Show it prominently, with its end time.
- A **Fault Lockout** means the heater failed its Fault Retries; nothing starts it until `clearFaultLockout`. Suggest checking the heater before clearing.
- `heater.reachable == false` means the service can't reach the WiFi controller; the rest of the heater fields are its last reading.
- `lastError` is cleared by the next command the heater takes, so a non-null value is current.
- `fuelDepthCm` and `auxTankGal` are null until the Fuel Calibration has two points; from then on every Sender Level reads a
  depth. Outside the measured points the service carries their slope on (held between empty and the tank's 23.5 cm inside
  height) and sets **`fuelDepthExtrapolated`** — show that reading as an estimate. Fuel-use learning ignores extrapolated
  depths, so `fuelUseFactor` still only moves on stretches measured between real points.
- Heater Fault detection is still based on an assumption about what the heater reports on a failed start; treat `heaterFault` as "the heater stopped itself" until that is verified.
