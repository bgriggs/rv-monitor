# Handoff: RV Off-Grid Systems Dashboard

## Overview
A local-network dashboard for a diesel-pusher RV: Victron power system, water-line freeze protection,
holding-tank heaters, the aux-tank diesel transfer pump, and the diesel heater manager. It answers
three questions at a glance — is there enough power, is anything going to freeze, is the heater
handling tonight — and lets the owner operate the physical systems with deliberate confirmation.

## About the Design Files
`RV Dashboard.dc.html` in this bundle is a **design reference created in HTML** — a working prototype
of the intended look and behavior, not production code to copy. The task is to **recreate it in the
target codebase's existing environment** (React, Vue, SwiftUI, native, etc.) using that codebase's
established patterns, component library, and data layer. If no front end exists yet, pick the most
appropriate framework for the project and implement the designs there.

The prototype carries its own mock data and scenario switchers so every state can be inspected;
in the real app those come from live sources.

## Fidelity
**High fidelity.** Final colors, typography, spacing, states and copy. Recreate the UI closely,
substituting the codebase's own primitives where they exist. The scenario/preview switchers in the
header and on the Generator and Diesel heater cards are **prototype-only affordances** — do not ship them.

## Screens / Views

Left nav, 178px wide, one screen at a time. Nav items in order:
Overview · Phone view · Power · Generator · Temperatures · Freeze protection · Heater fuel ·
Diesel heater · System health. A 6px dot on a nav item marks a standing alarm/stale condition in
that area.

### Shell (all screens)
- **Header**, 54px, `--panel` background, 1px `--line` bottom border, 18px horizontal padding:
  wordmark "Boondock" (15px/700, -0.01em) + "RV SYSTEMS" (11px, uppercase, 0.14em, `--ink3`),
  clock in mono 13px, then the prototype state switcher and the light/dark toggle
  (6px 11px, radius 8, 1px `--line`, 12px label).
- **Alert strip**, below the header, only present when something is wrong: horizontally scrollable
  row of pills — 6px 12px 6px 10px, radius 999, 1px border in the tone color, tinted background,
  7px dot (pulsing 2s for alarms), 12.5px/600 label in the tone color + 12.5px `--ink2` detail.
  Populated from: starter-battery alarm, fuel-pump fail-safe, inverter alarms/warnings, any stale or
  offline source, low sensor batteries, non-reporting sensors, circulation errors, Manual Override,
  Fault Lockout, heater manager disabled, Rationing, heater unreachable.
- **Main**, 16px padding, scrolls. Desktop screens are authored at 1440×900 and hold a
  `min-width: 1380px` 12-column grid (14px gap) that scrolls horizontally in a narrower pane.

### Overview
Vertical stack, 14px gap:
1. **Temps strip** — single non-wrapping row of pills (same geometry as the alert pills), one per
   sensor: 7px dot (`--ok`, `--warn` at or below 34 °F, `--stale` when not reporting), 12.5px name,
   mono 12.5px temperature, then an "All sensors" pill button. Sticky to the left edge at 100% width,
   scrollbar hidden (`scrollbar-width: none` + `::-webkit-scrollbar { display: none }`), and
   **click-drag to scroll** (mousedown captures `clientX` and `scrollLeft`, mousemove sets
   `scrollLeft = start - delta`, cursor `grab`/`grabbing`).
2. **Sources strip** — identical pill row: dot, source name, status word, plus a "System health" pill.
   Offline sources pulse.
3. **12-column grid**:
   - **Power flow**, span 7. Six-node diagram, 5 columns
     (`minmax(0,1fr) 30px minmax(0,1fr) 30px minmax(0,1fr)`) × 3 rows (`auto 26px auto`):
     row 1 = input source (shore/generator) → MultiPlus-II 3000 VA → AC loads;
     row 3 = battery — bus junction — PV charger on one axis, with the DC system hanging below the
     junction as a compact one-line box. Connectors are 2px dashed
     `repeating-linear-gradient(90deg, <tone> 0 8px, transparent 8px 14px)` with
     `background-size: 14px 2px`, animated by four keyframes — `flow` (leftward), `flowR`
     (rightward), `flowD` (down), `flowU` (up), 1.4–1.6s linear infinite. Direction follows real
     power: source and PV inward, bus down while charging / up while discharging, outward to AC loads.
     Inactive legs are flat `--line` with no animation. 7px junction dot.
   - **Diesel heater**, span 5 (row 2, column 1): Activity headline (9px dot + 23px/600 activity +
     "since …" line), Cabin temperature at mono 38px with its source, "Running/Off" + a four-step
     Heat Level indicator (11×16px cells, radius 3), the next thing that will happen, then the
     controls — on/off button, Heat Level 1–4 (38×38px), Wake Warm-up on/off, and the Wake Target
     time as a tap-to-edit mono field.
   - **Diesel heater fuel**, fixed 250px wide, beside the heater card: vertical tank gauge
     (46×118px, radius 9, fill by level), level at mono 40px, pump state, description, and the
     fail-safe banner when tripped.
   - **Freeze protection**, columns 1–5: outside temperature, water-circulation stage, tank-heater state.
   - **Generator**, columns 1–3: state dot + 23px state, the "running because" line, timer, run times,
     and Start…/Stop… buttons.

### Phone view
390×844 frame, same priorities stacked: alerts, battery, generator with its entry point, the four
power numbers as a 2×2 grid, freeze-protection summary, key temperatures. Controls are ≥44px.

### Power
Battery detail (SOC, voltage, current, power, consumed, time remaining, starter battery), solar banks
with charge stage and daily yield, inverter/charger with its four alarms, split-phase AC loads
(L1 inverter-backed, L2 only live on shore/generator), and the shore/generator input block.

### Generator
State with a plain-language "because" line, error state, auto-stop timer, the auto-start warning when
the service started it, Start…/Stop…, history, and auto-start settings.

### Temperatures
Auto-fill grid (min 280px): per-sensor card with temperature at mono 44px, a dashed
"24 H CHART — PLANNED" placeholder, humidity/pressure, and sensor-battery state. Non-reporting
sensors render in `--stale` with an em dash.

### Freeze protection
Two columns. Water-line circulation (outside temperature, stage, valve, last/next circulation, stage
settings with an edit form) and tank heaters (temperature, state, thresholds with an edit form,
30-day on-time, recent events).

### Heater fuel
Aux-tank gauge with 30%/90% marks, pump and mode, the fail-safe explanation, and manual pump control
(Pump ON with a visible 2:30 countdown and progress bar, Pump OFF, Return to Auto).

### Diesel heater
Activity card (headline, meaning, Manual Override / Fault Lockout / retry / Hold / clock / refused-command
blocks with their controls), Warm-up Plan with designed "not yet" empty states and the Heat Model in
plain words, the heater's own readings (labelled "last reading — heater unreachable" when it is),
Aux Tank & fuel (Sender Level, gallons absent until two Fuel Calibration points exist, Fuel Consumed,
calibration points, learned factor), settings form, commands, and recent activity as sentences.

### System health
One row per source: dot, name, description, status pill, relative age. Stale/offline sources are
violet with a dashed banner wherever their values appear, and their controls are disabled.

## Interactions & Behavior

### Confirmation flow (every physical action)
`confirm → pending → applied | rejected`. A modal (460px, radius 16, 22px padding) shows the title,
a plain-language consequence, and Cancel / CTA. On confirm it swaps to a pending row with a 14px
spinner (`spin 0.8s linear infinite`) and a label; after ~1.5s (real: settings ≈5s, heater commands
up to 35s) it either closes with a toast (bottom-center pill) or shows a red rejection block with a
Close button. Generator start first offers duration options (until stopped / 30 min / 1 h / 2 h).
The fuel-measurement dialog carries a text input (Fuel Depth in cm) and rejects non-numeric or
out-of-range values.

### Disabled states
Every control for a stale or offline source is disabled at 0.4–0.45 opacity. The fuel pump's controls
stay disabled while the fail-safe is tripped (it needs a physical power cycle).

### Validation
Circulation stages and tank thresholds accept whole numbers only, with per-field red borders and a
message; cross-field rules are rejected by the controller in the dialog (Stage 2 must be colder than
Stage 1; heater-off threshold must exceed heater-on). The heater's Wake Target temperature floor
**moves** with Minimum Temperature + Hysteresis and the error says the current floor. Settings are
all-or-nothing.

### Animations
`pulse 2s infinite` (alarms, running generator), `spin 0.8s` (pending), `flow/flowR/flowD/flowU`
1.4–1.6s (power flow dashes). Values jitter at 1 Hz via a sine offset to read as a live feed.

## State Management
Client state in the prototype: current screen, theme, scenario, 1 Hz tick, dialog (kind + phase +
copy), generator run/timer, pump countdown and override, per-form edit/draft/saved values, heater
activity preview, heater overrides (on/off, Heat Level, Away, Wake Warm-up, released/cleared/hold-ended),
and toast.

Real implementation needs: one ~1 Hz status per source (Victron, circulation controller, tank-heater
controller, fuel-pump controller, diesel-heater manager) with a last-update timestamp per source;
staleness derived from that timestamp (heater manager: stale after 150s, offline from its availability
flag); command endpoints returning accepted/rejected with a message; settings writes that are
atomic; an event stream for the heater's recent activity and the tank-heater events.

## Design Tokens

Dark (default) → Light:
- `--bg` oklch(0.155 0.008 250) → oklch(0.965 0.004 250)
- `--panel` oklch(0.205 0.009 250) → oklch(1 0 0)
- `--panel2` oklch(0.245 0.010 250) → oklch(0.955 0.005 250)
- `--line` oklch(0.31 0.012 250) → oklch(0.88 0.008 250)
- `--ink` oklch(0.95 0.005 250) → oklch(0.24 0.010 250)
- `--ink2` oklch(0.745 0.010 250) → oklch(0.46 0.012 250)
- `--ink3` oklch(0.58 0.012 250) → oklch(0.60 0.012 250)
- `--ok` oklch(0.80 0.105 175) → oklch(0.55 0.105 175)
- `--warn` oklch(0.83 0.135 78) → oklch(0.62 0.135 68)
- `--alarm` oklch(0.70 0.175 22) → oklch(0.55 0.185 25)
- `--stale` oklch(0.72 0.075 300) → oklch(0.50 0.090 300)

Tone tints are `color-mix(in oklab, <tone> 13%, var(--panel))`; alarm/warn blocks use 12–14%.

Typography: **Instrument Sans** 400/500/600/700 for UI, **JetBrains Mono** 400/500/700 for every
number (`font-variant-numeric: tabular-nums` on `body`). Sizes in use: 11, 11.5, 12, 12.5, 13, 13.5,
14, 15, 16, 17, 19, 20, 23, 26, 30, 33, 36, 38, 40, 44, 46, 56, 58, 62, 74.
Eyebrow labels: 11.5px uppercase, 0.14em tracking, `--ink3`, never wrapping.

Radii: 3 (heat-level cells), 7–9 (small buttons, inline boxes), 10–11 (buttons, nodes), 14 (cards),
16 (modal), 999 (pills). Spacing: 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 18, 22 px.
Shadow: dark `0 1px 0 oklch(1 0 0 / 0.04) inset`, light `0 1px 2px oklch(0.5 0.02 250 / 0.08)`;
modal `0 24px 60px oklch(0 0 0 / 0.45)`.

Formatting: temperatures one decimal + unit (`72.5 °F`), gallons two (`0.11 gal`), percentages one
(`78.2 %`), volts one (`13.6 V`), Heat Level as `Heat Level 3` or the four-step indicator — never a
percentage. Times Mountain, 12-hour with AM/PM; relative for recent/imminent, absolute for the
morning's plan.

## Vocabulary (use verbatim)
Minimum Temperature · Wake Target · Warm-up · Warm-up Plan · Warm-up Margin · Hold · Hold Limit ·
Away · Heat Level 1–4 · Hysteresis · Manual Override · Override Limit · Heater Fault · Fault Retry ·
Fault Lockout · Cabin (distinct from the Freightliner Cab) · Aux Tank · Transfer Pump · Sender Level ·
Fuel Depth · Fuel Calibration · Fuel Consumed · Rationing · Heat Model. State names stay plain
("Waiting to retry", not a code).

## Assets
None. No images, icon fonts or SVG artwork — every indicator is a CSS shape. Fonts load from Google
Fonts (Instrument Sans, JetBrains Mono); swap to the codebase's own font pipeline.

## Files
- `RV Dashboard.dc.html` — the whole dashboard: every screen, state and interaction.
- `support.js` — the prototype's runtime. **Not part of the design**; nothing in it should be ported.
- `claude-design-prompt.md`, `claude-design-prompt-diesel-heater.md` — the original briefs, including
  the full data model, state list, and control rules. Read these alongside the README.
