# Victron Cerbo GX — Data Map

Captured live from the Cerbo on 2026-09-13 (snapshot: [reference/cerbo-topics-2026-09-13.json](reference/cerbo-topics-2026-09-13.json), 3,519 topics).

## Connection

| Item | Value |
|---|---|
| Host | `192.168.10.100` |
| MQTT (TCP) | `1883` — open, **no auth** (anonymous connect succeeded) |
| MQTT (WebSocket) | `9001` — open |
| Portal ID | `0123456789ab` (placeholder: it is the Cerbo's own, from its MAC, and this repo is public) |
| Venus OS | FirmwareVersion `225280` (0x37000 → v3.70), build `20260224155852` |
| Units setting | `Settings/System/Units/Temperature = "fahrenheit"` (dbus values are always °C) |

### Protocol (dbus-flashmq)

- **Notify:** `N/0123456789ab/<service>/<instance>/<path>` → `{"value": X}` (`null` = invalid/not present)
- **Keepalive:** publish `R/0123456789ab/keepalive` at least every **60 s** or publishing stops. The first keepalive should have an empty payload (full republish); later ones use `{"keepalive-options": ["suppress-republish"]}`. The end of a full publish is signaled by `N/.../full_publish_completed`.
- **Read one path:** `R/0123456789ab/<service>/<instance>/<path>` with empty payload
- **Write:** `W/0123456789ab/<service>/<instance>/<path>` → `{"value": X}`

## Devices discovered

| Service | Instance | Device |
|---|---|---|
| `battery` | 279 | SmartShunt 500A/50mV (VE.Direct), 600 Ah, starter-voltage aux input enabled |
| `solarcharger` | 279 | SmartSolar MPPT VE.Can 150/100 rev2 — "Solar Bank 1" |
| `solarcharger` | 277 | SmartSolar MPPT VE.Can 150/100 rev2 — "Solar Bank 2" |
| `vebus` | 276 | MultiPlus-II 12/3000/120-50 2x120V — "Inverter" (split-phase, L2 passthru) |
| `generator` | 0 | Generator start/stop (relay-switched, `Type=0`), dbus-generator 1.7.7 |
| `digitalinput` | 1 | GX digital input 1, type Generator — "Generator" |
| `temperature` | 20,21,28,30,31,33,34 | RuuviTag BLE sensors (see below) |
| `system` | 0 | Aggregates (systemcalc) |

## Dashboard fields

### Battery (SOC)

| Field | Topic | Unit | Sample |
|---|---|---|---|
| SOC | `system/0/Dc/Battery/Soc` | % | 99.7 |
| Voltage | `system/0/Dc/Battery/Voltage` | V | 13.45 |
| Current | `system/0/Dc/Battery/Current` | A (+ charging) | 0.4 |
| Power | `system/0/Dc/Battery/Power` | W | 5.4 |
| Consumed Ah | `system/0/Dc/Battery/ConsumedAmphours` | Ah | -1.6 |
| Capacity | `system/0/Dc/Battery/Capacity` | Ah | 600 |
| Time to go | `system/0/Dc/Battery/TimeToGo` | s (null when charging) | null |
| State | `system/0/Dc/Battery/State` | 0 idle, 1 charging, 2 discharging | 0 |
| Starter battery V | `battery/279/Dc/1/Voltage` | V | -0.01 ⚠ |
| Alarms | `battery/279/Alarms/*` | 0 ok, 1 warn, 2 alarm | `LowStarterVoltage=2` ⚠ |

### DC system

| Field | Topic | Unit | Sample |
|---|---|---|---|
| DC loads power | `system/0/Dc/System/Power` | W | 71 |
| DC loads current | `system/0/Dc/System/Current` | A | 5.3 |
| Inverter/charger DC | `system/0/Dc/InverterCharger/Power` | W (+ = charging battery) | 86 |

### PV chargers

Totals: `system/0/Dc/Pv/Power` (W), `system/0/Dc/Pv/Current` (A).

Per MPPT (`solarcharger/279` = Bank 1, `solarcharger/277` = Bank 2):

| Field | Path | Unit / values |
|---|---|---|
| Name | `CustomName` | string |
| PV power | `Yield/Power` | W |
| PV voltage | `Pv/V` | V |
| Output current | `Dc/0/Current` | A |
| Output voltage | `Dc/0/Voltage` | V |
| Charge state | `State` | 0 Off, 2 Fault, 3 Bulk, 4 Absorption, 5 Float, 6 Storage, 7 Equalize, 245 Starting-up, 252 External control |
| Error | `ErrorCode` | 0 = none |
| Off reason | `DeviceOffReason` | bitmask (1 = no/low input power) |
| Yield today / history | `History/Daily/0/Yield` (kWh), `History/Daily/0/MaxPower` (W) | |
| Lifetime yield | `Yield/User` | kWh |

### AC loads

| Field | Topic | Unit | Sample |
|---|---|---|---|
| L1 load | `system/0/Ac/ConsumptionOnOutput/L1/Power` | W | 273 |
| L2 load | `system/0/Ac/ConsumptionOnOutput/L2/Power` | W | 347 |
| L1/L2 voltage, current | `.../L{1,2}/Voltage`, `.../L{1,2}/Current` | V, A | 123.2 V |
| Output frequency | `system/0/Ac/Consumption/Frequency` | Hz | 60.09 |
| Inverter mode | `vebus/276/Mode` | 1 Charger only, 2 Inverter only, 3 On, 4 Off | 3 |
| Inverter state | `vebus/276/State` | 0 Off, 1 Low power, 2 Fault, 3 Bulk, 4 Absorption, 5 Float, 6 Storage, 7 Equalize, 8 Passthru, 9 Inverting, 10 Power assist, 244 Sustain, 252 External control | 5 |
| Inverter alarms | `vebus/276/Alarms/{Overload,LowBattery,HighTemperature,Ripple}` | 0/1/2 | 0 |

> The MultiPlus-II 2x120V only inverts L1. L2 is passthru (`vebus/276/Ac/State/SplitPhaseL2Passthru = 1`), so L2 loads are powered only while shore/generator is connected. The UI should make this clear.

### Shore (AC input)

| Field | Topic | Unit | Sample |
|---|---|---|---|
| Source | `system/0/Ac/ActiveIn/Source` | 0 n/a, 1 grid, 2 generator, 3 shore, 240 inverting | 3 |
| Connected | `vebus/276/Ac/ActiveIn/Connected` | 0/1 | 1 |
| L1/L2 power | `system/0/Ac/ActiveIn/L{1,2}/Power` | W | 358 / 347 |
| Total input power | `vebus/276/Ac/ActiveIn/P` | W | 706 |
| L1/L2 voltage, current | `system/0/Ac/ActiveIn/L{1,2}/{Voltage,Current}` | V, A | 123.2 V / 3.44 A |
| Frequency | `system/0/Ac/ActiveIn/Frequency` | Hz | 60.31 |
| Input current limit | `vebus/276/Ac/In/1/CurrentLimit` (writable, `CurrentLimitIsAdjustable=1`) | A | 20 |

> Only **one** AC input is configured (`Settings/SystemSetup/AcInput1 = 3` shore). The generator feeds that same input through a transfer switch (confirmed), so the Cerbo reports generator power as "shore". Generator-vs-shore has to come from `generator/0/State`, or from the generator digital input once it's fixed.

### Temperatures

No wired temperature inputs are enabled (`adc/0` all `Function=0`). MPPT, VE.Bus and SmartShunt temperatures are all `null`. Every available temperature comes from RuuviTag BLE sensors:

| Instance | Name | Temp °C (sample) | Humidity | Pressure | Tag battery |
|---|---|---|---|---|---|
| 30 | Cabin | 23.5 | 35.7 % | 751.6 hPa | 2.96 V |
| 34 | Outside | 19.3 | 49.1 % | — | 2.69 V |
| 28 | Fridge (`TemperatureType=1`) | 11.1 | 57.2 % | 751.7 hPa | 2.83 V |
| 33 | Tanks | 19.8 | 46.9 % | — | 3.01 V |
| 31 | InvCompart | 24.2 | 37.5 % | — | 2.97 V |
| 20 | Diesel Heater Compartment | 21.3 | 42.6 % | — | **2.48 V, `Alarms/LowBattery=1`** ⚠ |
| 21 | Freightliner Cab | 23.5 | 33.3 % | 751.5 hPa | 2.91 V |

Paths per sensor: `temperature/<n>/{Temperature,Humidity,Pressure,BatteryVoltage,Alarms/LowBattery,CustomName,Connected,Status}`.

An eighth tag is paired but publishing nothing: `ble/0/Devices/ruuvi_f7a216280164` ("Ruuvi 0164"). It's either out of range or has a dead battery.

**Discover sensors dynamically** by subscribing to `N/+/temperature/+/CustomName`. Don't hard-code instances, because BLE instances can change when tags are re-paired.

### Generator (manual start/stop)

| Field | Topic | Values |
|---|---|---|
| State | `generator/0/State` | 0 Stopped, 1 Running, 2 Warm-up, 3 Cool-down, 4 Stopping, 10 Error |
| Running by | `generator/0/RunningByConditionCode` | 0 Stopped, 1 Manual, 2 TestRun, 3 LossOfComms, 4 SOC, 5 AC load, 6 Batt current, 7 Batt voltage, 8 Inverter high temp, 9 Inverter overload |
| Runtime (current run) | `generator/0/Runtime` | s |
| Today runtime | `generator/0/TodayRuntime` | s |
| Total runtime | `generator/0/AccumulatedRuntime` | s (2,435,242 ≈ 676 h) |
| Last start | `system/0/Ac/Genset/LastStartTime` | unix epoch |
| Manual start flag | `generator/0/ManualStart` | 0/1 (**writable**) |
| Timed run | `generator/0/ManualStartTimer` | seconds (**writable**, set before `ManualStart=1`) |
| Auto-start enabled | `generator/0/AutoStartEnabled` | 0/1 (writable) |
| Quiet hours active | `generator/0/QuietHours` | 0/1 |
| Error | `generator/0/Error` | 0 none, 1 remote disabled, 2 remote fault |
| Alarms | `generator/0/Alarms/*` | 0/1/2 |
| Relay | `system/0/Relay/0/State` | 0/1 (relay 1 function = generator start/stop) |
| Running feedback input | `digitalinput/1/State` | 10 Stopped, 11 Running |

**Commands**

```
# Start (open-ended)
W/0123456789ab/generator/0/ManualStart        {"value": 1}
# Start for N seconds
W/0123456789ab/generator/0/ManualStartTimer   {"value": 3600}
W/0123456789ab/generator/0/ManualStart        {"value": 1}
# Stop
W/0123456789ab/generator/0/ManualStart        {"value": 0}
```

Auto-start conditions configured today: **SOC start at 25 %, stop at 75 %** (`Settings/Generator0/Soc/*`). Quiet hours, test run and the other conditions are disabled.

## Anomalies to verify on-site

1. **Starter-battery alarm.** SmartShunt has `HasStarterVoltage=1` but `Dc/1/Voltage = -0.01 V`, so `Alarms/LowStarterVoltage = 2` and `Alarms/Alarm = 1`. Either the aux wire is disconnected or the aux input should be set to "none"/"temperature". The dashboard will show a standing alarm until this is fixed.
2. **Generator feedback input disagrees.** `digitalinput/1/State = 11` (Running, `InputState=1`), but `generator/0/State = 0` and the AC source is shore. `LinkToExternalStatus = 0`, so the generator service ignores the input. The input is probably inverted (`Settings/DigitalInput/1/InvertTranslation`) or floating. Fix this before the UI trusts it.
3. **Ruuvi "Diesel Heater Compartment"** has a low battery (2.48 V).
4. **Ruuvi 0164** is paired but not reporting.
