# Claude Design — Starting Prompt

Paste everything below the line into Claude Design.

---

Design a **live monitoring and control dashboard for an off-grid RV**. It's a web app on the RV's local network. It shows the electrical system (Victron), temperatures, and three custom freeze-protection and fuel controllers, and it lets the owner start and stop the generator and operate a few controls safely.

## Who uses it, and where

- The RV owners, inside the RV. They're technically comfortable, but they want answers at a glance: *Is the battery okay? Is anything freezing? Is the generator running? Did something fail?*
- **Primary screen:** a PC-sized display in a desktop browser, used mostly with a mouse. Design at **1440×900**, and make sure it scales up well to 1920×1080. It may be left open as a status screen, including at night.
- **Secondary, lower priority:** a phone in portrait (**390×844**) for quick checks. A single stacked overview is enough.
- It must be readable in a dark RV at night without lighting up the room, and in daylight. Provide **dark (default) and light** themes.

## Systems and data

Values update in real time, about once per second. All temperatures are °F. The sample values below come from the real system unless marked illustrative.

### 1. Battery
12 V lithium bank, 600 Ah, measured by a shunt.
- **State of charge 99.7 %**: the single most important number on the screen
- Voltage 13.45 V · current +0.4 A (positive = charging) · power 5 W
- State: idle / charging / discharging
- Time remaining (shown only when discharging), e.g. "31 h"
- Consumed: -1.6 Ah
- Starter battery voltage: *currently an alarm* (reads 0.0 V). Design how a standing alarm looks.

### 2. Solar (two charge controllers)
- Total PV power, e.g. 640 W (illustrative daytime value; 0 W at night)
- Per controller ("Solar Bank 1", "Solar Bank 2"): PV power W, panel voltage V, output current A, charge stage (Off, Bulk, Absorption, Float, Storage, Equalize, Fault), today's yield kWh, today's max W

### 3. DC loads
- DC system power 71 W, current 5.3 A

### 4. Inverter/charger and AC
MultiPlus-II 3000 VA, split-phase 120 V.
- **AC loads:** total 620 W, as L1 273 W and L2 347 W (each with voltage ~123 V and current)
- **Important:** only L1 is backed by the inverter. **L2 has power only when shore or generator is connected.** The design should make it obvious when L2 loads are unpowered.
- Inverter mode: On / Off / Charger only / Inverter only
- Inverter state: Off, Inverting, Passthru, Bulk, Absorption, Float, Storage, Power assist, Fault
- Inverter alarms: overload, low battery, high temperature, ripple (each ok / warning / alarm)

### 5. Shore / generator input
Shore power and the generator reach the inverter through a transfer switch on a single input, so only one can be the source at a time.
- Source: **Shore**, **Generator**, or **None (inverting)**
- Connected yes/no · total input 706 W (L1 358 W, L2 347 W) · 123 V · 60.3 Hz
- Input current limit 20 A

### 6. Generator (remote start/stop through the Victron system)
- State: Stopped / Warming up / Running / Cooling down / Stopping / Error
- Running because: Manual, Low battery SOC (auto-start), Test run, and others
- Current run time, today's run time, total hours (676 h), last started (Sep 12, 1:11 AM)
- Auto-start is **enabled**: starts at 25 % SOC and stops at 75 %
- Quiet hours active yes/no
- **Controls:** Start (until stopped), Start for a set time (30 min / 1 h / 2 h / custom), Stop.
  - When running on a timer, show the remaining time.
  - If the generator was started by auto-start (not manually), explain that Stop may not override it.

### 7. Temperatures (seven wireless sensors)
Each sensor has a name, temperature, humidity, sometimes barometric pressure, and a sensor battery level.

| Sensor | Temp | Humidity | Pressure |
|---|---|---|---|
| Cabin | 74.2 °F | 36 % | 751.6 hPa |
| Outside | 66.7 °F | 49 % | — |
| Fridge | 52.0 °F | 57 % | 751.7 hPa |
| Tanks | 67.6 °F | 47 % | — |
| Inverter compartment | 75.6 °F | 37 % | — |
| Diesel heater compartment | 70.3 °F | 43 % | — (**sensor battery low**) |
| Freightliner cab | 74.4 °F | 33 % | 751.5 hPa |

Also design the state for a sensor that is **paired but not reporting** ("Ruuvi 0164").

### 8. Water line freeze protection (circulation valve)
When it's cold, a valve opens briefly and regularly so water circulates and the lines don't freeze.
- Following sensor: **Outside** · current 66.5 °F · last read 12 s ago
- Stages:
  - **Stage 1:** at or below 36 °F, circulate every 20 min for 10 s
  - **Stage 2:** at or below 18 °F, every 10 min for 15 s
- Active stage: none (warm) / Stage 1 / Stage 2
- Valve: closed / open (open for only seconds at a time)
- Last circulation (time and duration); next circulation (estimated countdown)
- Last error with its time, e.g. "Temperature unavailable". Show only if recent.
- **Controls:** edit each stage's threshold, interval and duration. Whole numbers only. Stages can't be added or removed.

### 9. Tank heaters
A relay powers the holding-tank heaters when it's cold.
- Following sensor: **Tanks** · 67.6 °F
- Heaters: on / off · changed 23 min ago
- Turns on at or below 34 °F, off above 34.5 °F
- Heater on-time over the last 30 days: 0 h (0 %)
- Recent on/off events: up to 100, each with timestamp and temperature
- **Controls:** edit the on/off thresholds. Saving briefly switches the heaters off, so the confirmation should warn about that.

### 10. Diesel heater fuel (aux tank transfer pump)
A small auxiliary tank feeds the diesel heater. A pump refills it from the main fuel tank.
- **Aux tank level 91.5 %.** The reading is noisy, so display a smoothed value.
- Pump: on / off
- Mode: Auto or Manual
- State, with plain-language descriptions:
  - **Idle:** full enough; refills below 30 %
  - **Pumping:** stops at 90 % or after 3 minutes
  - **Waiting to retry (1 h):** a refill didn't finish, retrying in an hour
  - **Waiting to retry (6 h):** repeated refill failures; check the fuel supply
  - **Manual:** the user is controlling the pump
  - **Fail-safe tripped:** the pump ran too long and locked out. **Someone must power-cycle the controller.** This is a serious, persistent alert.
- **Controls:**
  - **Pump ON:** manual, limited to **2 min 30 s** with a visible countdown, then it turns off automatically
  - **Pump OFF**
  - **Return to Auto**
  - All pump controls are disabled while fail-safe is tripped.

### 11. System health
Each of the four data sources can be **Online**, **Stale** ("last update 3 min ago") or **Offline**: the Victron system, the circulation controller, the tank heater controller, and the fuel pump controller. When a source is stale or offline, its values must look clearly out of date (not just greyed out slightly), and its controls are disabled.

## Screens to design

1. **Overview (desktop, 1440×900).** Everything important on one screen with no scrolling:
   - battery SOC and flow;
   - a clear **power flow** (Solar + Shore/Generator → Inverter/charger → Battery ↔ AC loads / DC loads);
   - generator status with a start/stop entry point;
   - a freeze-protection summary (outside temp, circulation stage, tank heaters on/off);
   - the diesel heater fuel level;
   - key temperatures (Cabin, Outside, Fridge);
   - an alert strip showing active alarms, stale sources and low sensor batteries.
2. **Overview (phone portrait, lower priority):** the same priorities, stacked. Battery and alerts come first.
3. **Power detail:** battery, both solar controllers, DC loads, AC loads per leg (with the L2 "shore only" caveat), shore/generator input, inverter state and alarms.
4. **Generator:** status and history numbers, plus the **full control flow**:
   - start → choose duration → confirm → pending ("Starting…") → running with timer → stop → confirm → cooling down → stopped;
   - an error state;
   - the "running by auto-start" state.
5. **Temperatures:** all sensors, including the low-battery and not-reporting states. Leave room for a 24-hour mini chart per sensor (planned).
6. **Freeze protection:** circulation and tank heaters side by side, with their settings-edit flows (inline validation, confirm, pending, success, and "rejected" with an error message).
7. **Diesel heater fuel:** level, state explanation, and the manual pump flow (confirm → countdown → auto-off), plus the fail-safe lockout state.
8. **System health:** source connectivity with last-update times.

Also show key states on the relevant screens:
- **normal night on shore power** (the real values above);
- **a cold morning off-grid** (illustrative): SOC 48 % charging at +80 A; generator running manually with 42 min left on its timer; solar 640 W; outside 29 °F; circulation Stage 1 active with next run in 12 min; tank heaters on for 3 h 10 m; fuel pump pumping at 62 %;
- **a source offline**;
- **fuel pump fail-safe tripped**.

## Design direction

- **Glanceable instrument panel, not a spreadsheet.** A few large, confident numbers, with detail one click away. The desktop layout can show more at once than a phone, but it should still have a clear hierarchy.
- Color means status: normal / warning / alarm / stale. Don't use red or amber decoratively. Normal operation should look calm.
- Dark theme is the default and should feel comfortable at night (no large bright surfaces). Make sure contrast is still accessible.
- Use tabular numerals so live-updating values don't jitter.
- Controls sized for comfortable mouse use, with clear hover and focus states. They should also still work on a touchscreen PC.
- Controls that change physical equipment always use a deliberate confirmation (e.g. a confirm dialog or press-and-hold), then show pending → confirmed / failed. Never flip a switch optimistically. There's no login or PIN, so this confirmation step is the guard against accidental clicks.
- Plain language over device jargon: "Waiting to retry (1 h)", not "SHORT_WAIT"; "Shore power", not "AC-in 1".
- Its own clean visual identity. Don't imitate Victron's VRM or GX styling.

## Implementation notes

- It will be built in **React + TypeScript**. Live data arrives over a WebSocket, about 1 update per second.
- Build it from reusable components, for example:
  - metric tile
  - SOC gauge
  - power-flow diagram
  - sensor card
  - status pill (online / stale / offline)
  - alert strip
  - confirm dialog
  - countdown button
  - settings form with validation
  - sparkline / mini chart
- Any value can be missing (`null`), for example no time remaining while charging, or no pressure on some sensors. Design the empty presentation, and don't show "0" for missing values.
