# Claude Design — Diesel Heater Add-on Prompt

Paste everything below the line into the same Claude Design conversation as
[claude-design-prompt.md](claude-design-prompt.md). It adds one system, one screen and an Overview tile.

---

Add one more system to the RV dashboard: the **diesel heater manager**. It's a fifth data source, and it needs its own screen plus a place on the Overview.

Keep everything already established — dark default, 1440×900 first, glanceable instrument panel, deliberate confirmation before anything physical moves, tabular numerals, designed empty states for `null`.

**Don't confuse it with the section you already have.** "Diesel heater fuel" is the *Aux Tank and its Transfer Pump* — a separate controller that refills the small tank. This new system is the *heater itself*: when it runs, how hard, and why. They share one number (how much diesel is in the Aux Tank), and they belong on adjacent screens.

## What it does, in the owner's words

A service on the RV's network runs the diesel heater overnight so nobody has to get up and fiddle with it. It has three jobs:

1. Never let the **Cabin** fall below the **Minimum Temperature**.
2. Have the Cabin at the **Wake Target** temperature by a chosen time in the morning, starting as late as it can get away with.
3. Burn as little diesel as possible, by learning how this RV heats up and cools down (its **Heat Model**).

The dashboard **shows** what the service is doing and **adjusts its settings**. It never commands the heater directly — the service owns the heater, and treats any change it didn't make as someone taking over by hand.

### Use these words

This system has a strict vocabulary. Use these names in the UI, capitalized as written, rather than inventing synonyms:

**Minimum Temperature** (not "min temp" or "frost protection") · **Wake Target** (not "schedule" or "timer") · **Warm-up** (not "preheat") · **Warm-up Plan** · **Warm-up Margin** · **Hold** and **Hold Limit** (not "keep warm") · **Away** (not "vacation mode") · **Heat Level** 1–4 (not "power" or "fan speed") · **Hysteresis** (not "deadband") · **Manual Override** and **Override Limit** · **Heater Fault**, **Fault Retry**, **Fault Lockout** · **Cabin** (the living space — the Freightliner **Cab** is a different room, already on the Temperatures screen) · **Aux Tank** · **Transfer Pump** · **Sender Level** (a raw percentage from a noisy float sender, *not* a fuel quantity) · **Fuel Depth** · **Fuel Calibration** · **Fuel Consumed** · **Rationing** · **Heat Model**.

Plain language is still right for *states* — "Waiting to retry", not `SHORT_WAIT`.

## The data

One JSON status arrives about once a second. Temperatures are °F, fuel is US gallons, depth is cm. Timestamps are UTC — **display them in Mountain Time**, since that's where the RV lives. The Wake Target's time of day is already Mountain `HH:mm`.

### Activity — the headline

Exactly one of six, with when it started. This is the single most important thing on the section:

| Activity | What it means to the owner |
|---|---|
| **Minimum** | Watching the Cabin; will start the heater if it reaches the Minimum Temperature |
| **Warm-up** | Running now to reach the Wake Target in time |
| **Hold** | At the target, keeping it there until the wake time (or the Hold Limit) |
| **Manual Override** | Someone worked the heater by hand or in its phone app. **All control is paused, including the Minimum Temperature**, until midnight or until released |
| **Fault Lockout** | The heater failed its Fault Retries. Nothing will start it until a person clears it |
| **Disabled** | Turned off in settings. Nothing is protecting anything |

### The rest of the status

- **Temperatures:** Cabin (with its source: the **Ruuvi** sensor, the heater's own **Panel** sensor, or **unavailable**), Outside, Intake, Panel.
- **Heater:** reachable yes/no · on/off · run state (*Stopped, Starting, Heating, Stopping, Ventilate starting, Ventilate stopping*) · Heat Level 1–4 · mode (*Manual* — the only one the service uses — *Thermostat*, *Fan*) · fault code (**99 means no fault**; any other number is one) · last fault code · supply voltage.
- **Warm-up Plan** for the next Wake Target: wake time, target °F, when it will start, when it aims to be at the target ("reach by", which is earlier than the wake time by the Warm-up Margin), the Heat Level cap it will use, the planned levels over time, estimated fuel, whether it's carrying extra learning margin, and whether the target is **reachable** at all. The whole plan is **absent** while Away, while Rationing, while holding the target, or before the clock is synchronized.
- **Hold:** started at, ends at (the Hold Limit).
- **Manual Override:** started at, ends at (midnight).
- **Faults:** Fault Retries used, and the earliest the next retry may start.
- **Fuel:** Sender Level % · Transfer Pump state (*Idle, Pumping, Waiting to retry, Manual, Fail-safe*) · Fuel Depth cm and **Aux Tank gallons**, both of which are **absent until the Fuel Calibration covers the current Sender Level** · Fuel Consumed gallons and the time it has been counting from · how many Fuel Calibration points exist · a learned fuel-use factor (1.0 = exactly the manufacturer's published rates).
- **Heat Model:** how many Warm-ups it has learned from, when it last fitted, how many minutes of history, the learned loss per minute and the gain per minute at each Heat Level, and a start delay. **Until it has learned 5 Warm-ups it deliberately starts an hour earlier than it needs to** — say that in plain words rather than showing raw coefficients as the headline.
- **Clock synchronized:** false while Warm-ups and Holds wait for the clock to be set.
- **Last error:** why the heater didn't take the last command. It's cleared the moment a command succeeds, so if it's there, it's current.

### Real values, right now

Use these for the calm default state — they're from the actual system this evening:

Activity **Minimum** since 7:39 PM · Cabin **72.5 °F** from the Ruuvi · Outside **53.7 °F** · Intake 59 °F · Panel 68 °F · heater reachable, **off**, Stopped, Heat Level 1, Manual mode, fault code 99, last fault code 32, **13.6 V** · Warm-up Plan: start **5:10 AM**, reach **67 °F** by **6:10 AM**, wake **7:30 AM**, Heat Level cap 4, estimated **0.107 gal**, extra learning margin **yes**, reachable **yes** · no Hold, no Manual Override, 0 Fault Retries used · Sender Level **78.2 %**, Transfer Pump Idle, Aux Tank gallons **not available** (only 1 Fuel Calibration point), Fuel Consumed **0.00 gal** since 7:39 PM, fuel-use factor 1.0 · Heat Model: **0 Warm-ups learned**, 2 minutes of history · clock synchronized · no error.

Note what that says about the empty states: a brand-new install has **no Aux Tank gallons and no learned Heat Model**, and that has to look like "not yet", not like a fault.

## States to design

The calm one matters least. These are the ones worth your attention:

1. **Holding the Minimum Temperature** — the real values above. Heater off, nothing happening, a plan for the morning. Should look restful.
2. **Warm-up running** (illustrative): Warm-up since 4:55 AM, Cabin 52.3 °F and climbing, Outside 18 °F, heater on, Heating, Heat Level 4, reach 67 °F by 6:10 AM, estimated 0.31 gal, Fuel Consumed 0.19 gal so far. Show progress toward the target and toward the deadline.
3. **Hold** — at 67 °F, holding until the 7:30 AM wake time, Hold Limit 4 h, with an **End Hold** control.
4. **Manual Override** — prominent, explains that *nothing* is protecting the Minimum Temperature, shows it ends at midnight, and offers **Release**. This is the state most likely to surprise someone.
5. **Fault Lockout** — a persistent alert: the heater tried and stopped itself, Fault Retries are used up, nothing will start it. Suggest checking the heater before clearing. Also design the *interim* state: "Fault Retry 2 of 3, next attempt 5:25 AM".
6. **Heater unreachable** — the service can't reach the heater's WiFi controller. Every heater field shown is a **last reading**, and must look like one. This is different from the service itself being stale.
7. **Service stale or offline** — stale after 150 s without a status; offline when its availability says so. When it's down **nothing controls the heater** and there's no fallback: the owner takes over in the heater's own phone app. Say that. All controls disabled.
8. **Away** — only the Minimum Temperature is kept; no Warm-up, no Hold, no plan.
9. **Rationing** — the Aux Tank can't be refilled (the Transfer Pump has given up or its state is unknown), so Warm-ups and Holds stand down and only the Minimum Temperature is protected.
10. **Disabled** — must look deliberately switched off, not broken, while still making clear nothing is protecting the Cabin.
11. **Clock not synchronized** — Warm-ups and Holds are waiting for the clock; Minimum Temperature protection carries on regardless.
12. **Target not reachable** — even starting as early as allowed (8 hours ahead) the heater can't reach the Wake Target, so it starts as early as it may at full heat and will fall short.
13. **Last command refused** — an error with its time, alongside otherwise-normal values.

## Controls

Two kinds, both going through the service, both needing the established confirm → pending → confirmed / failed treatment. Settings answer within about 5 seconds; commands can take up to 35, because the service may be mid-conversation with the heater. **Everything is disabled while the source is stale or offline.**

### Settings

A form with inline validation:

| Setting | Default | Range |
|---|---|---|
| Enabled | on | — |
| Minimum Temperature | 45 °F | 35–70 |
| Hysteresis | 5 °F | 1–10 |
| Fault Retries | 3 | 0–3 |
| Wake Target time | 07:30 | time of day, Mountain |
| Wake Target temperature | 67 °F | at least Minimum Temperature + Hysteresis, at most 80 |
| Hold Limit | 240 min | 15–720 |
| Warm-up Margin | 20 min | 0–120 |

Two things to get right: the Wake Target temperature's floor **moves** with the other two fields, so show why a value is rejected; and **turning Enabled off needs its own confirmation** that says plainly that nothing will then protect the Minimum Temperature. Settings are all-or-nothing — a rejected edit changes nothing.

### Commands

| Command | When it's offered | Notes |
|---|---|---|
| **Release** the Manual Override | Only during one | The service takes the heater over as it finds it |
| **Clear** the Fault Lockout | Only during one | Confirm, and suggest checking the heater first |
| **End Hold** | Only during a Hold | |
| **Away** on / off | Always | Turning it on ends any Warm-up or Hold — say so in the confirmation |
| **Record a fuel measurement** | Not while the Transfer Pump is filling or its state is unknown | Asks for the **Fuel Depth in cm, measured from the Aux Tank's inside bottom**. This is how the Aux Tank gallons reading gets calibrated; two points around the current Sender Level are needed before gallons appear |
| **Reset Fuel Consumed** | Always | Confirm — it starts the count over |

A command that doesn't apply fails with a message rather than silently doing nothing, so design the failure toast/inline error.

## Where it goes

- **New screen, "Diesel heater"** — add it to the screens list, next to the existing "Diesel heater fuel" screen. It carries the Activity headline, the temperatures, the heater's own state, the Warm-up Plan, the fuel figures, what the Heat Model has learned, the settings form, the commands, and a **recent activity list**.
- **Recent activity** (from an event stream) as plain sentences with times: Warm-up started · reached the target at 6:04 AM, on time · Hold started, ends 7:30 AM · Hold ended (limit / user / Away) · heater commanded on at Heat Level 4 · Manual Override started (switched on by hand) / ended · Heater Fault · Fault Retry · Fault Lockout / cleared · Rationing started / ended · heater unreachable / back · Cabin source changed to the Panel sensor · fuel measurement recorded · settings changed · enabled / disabled · Away changed.
- **On the Overview:** one tile that answers "is the heater handling tonight?" — the Activity, the Cabin temperature, whether the heater is running and at what Heat Level, and the next thing that will happen ("Warm-up at 5:10 AM" / "at 67 °F until 7:30 AM").
- **In the alert strip:** Manual Override, Fault Lockout, Disabled, Rationing, heater unreachable, and the service being stale or offline.

## Formatting

Temperatures one decimal with the unit (`72.5 °F`), gallons two (`0.11 gal`), percentages one (`78.2 %`), volts one (`13.6 V`). Times in Mountain Time, 12-hour with AM/PM to match the rest of the dashboard; relative ("4 min ago", "in 38 min") for anything recent or imminent, absolute for the morning's plan. Heat Level as `Heat Level 3` or a 4-step indicator, never a percentage.
