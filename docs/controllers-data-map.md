# Custom Controllers — Data Map

Compiled 2026-09-13 from the source repos plus a live, read-only probe of each device. For the Victron Cerbo, see [victron-data-map.md](victron-data-map.md).

## Network inventory

| System | Repo | Host / IP | Hardware | Interfaces | Auth |
|---|---|---|---|---|---|
| Victron Cerbo GX | — | `192.168.10.100` | Cerbo GX, Venus OS 3.70 | MQTT 1883, MQTT-WS 9001, Modbus TCP 502 | none |
| Water line circulation | `C:\code\rv-circulate-water` | `circulate` → `192.168.10.50` | Raspberry Pi, .NET 8, solenoid relay on GPIO26 | Local Mosquitto 1883 (MQTT 5 client) | none |
| Tank heaters | `C:\code\tank-controller` | `tank-controller` → `192.168.10.241` | Raspberry Pi 4, .NET 10, relay on GPIO26 | Local Mosquitto 1883, HTTP 80 | none |
| Diesel heater fuel pump | `C:\code\heater-pump-controller` | `heater-controller` → `192.168.10.240` (DHCP) | ESP32, Arduino | Built-in PicoMQTT **broker** 1883 (3.1.1 only), HTTP 80, mDNS | none |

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
