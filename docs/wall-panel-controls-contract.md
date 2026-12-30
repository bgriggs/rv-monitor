# Wall panel controls — interface contract

The agreed interface for two new controls, written before any of it was built so the tank controller, the
diesel heater manager and rv-monitor could be changed in parallel against the same thing.

**This document is the contract.** If an implementation finds a clause unworkable, it builds the closest
faithful version and records the difference under [Deltas](#deltas) at the bottom — it does not quietly
diverge, because the other two sides were built against the text as written.

## Why the controls live in the controllers

Both controls could have been faked from rv-monitor. Neither is, for the same reason.

- **Heater on/off and heat level.** The diesel heater manager treats any heater change it did not make as a
  Manual Override, which pauses *all* control — the Minimum Temperature included — until midnight. A switch
  on the wall panel that commanded the heater directly would silently turn freeze protection off for the
  night. So the manager gains the command, makes the change itself, and keeps protecting the floor while it
  does.
- **Tank heater override.** The tank controller exposes only its two thresholds, and every threshold edit
  restarts its control loop and briefly drops the heaters. Faking an override by slamming the thresholds
  would also leave "back to auto" depending on rv-monitor remembering the originals across restarts. So the
  controller gains a real override.

The rule both sides follow: **a user control can take the heat away, but it cannot let anything freeze.**

---

## 1. Tank heater override — `tank-controller`

### MQTT

| Topic | Dir | Retained | QoS | Payload |
|---|---|---|---|---|
| `rv/tank-controller/override/set` | → device | **must not** be | 1 | `{"requestId","mode","minutes"}` |
| `rv/tank-controller/override/set/result` | device → | no | 0 | `{"requestId","success","errors":[],"override":{…}\|null}` |
| `rv/tank-controller/status` | device → | yes | — | existing status, plus `"override"` below |

`mode` is `"on"`, `"off"` or `"auto"`. `minutes` is a whole number from 1 to 720, required for `on` and
`off` and ignored for `auto`. `requestId` is echoed on the result so rv-monitor can correlate it; the
existing `config/set/result` has no correlation ID, this one must.

Added to the status:

```jsonc
"override": null                       // following the thresholds
"override": {                          // overridden
  "mode": "on",                        // "on" | "off"
  "startedAt": "2026-09-21T03:10:00Z", // UTC
  "endsAt":    "2026-09-21T07:10:00Z"
}
```

A retained `override/set` left on the broker is refused and cleared, as the diesel heater manager already
does for its own request topics.

### Behavior

- **`on`** — the relay is held on until `endsAt`, whatever the thresholds say.
- **`off`** — the relay is held off until `endsAt`, **except** at or below the **freeze floor** of
  **33 °F**. If the tank temperature reaches it, the override ends, the thresholds take over again, and the
  status shows `override: null`. A request for `off` while already at or below the floor is refused with an
  error. The floor is a constant, not a setting: it is the one thing this control may not be used to
  disable.
- **`auto`** — ends any override at once. Refusing `auto` when nothing is overridden would only make the
  panel's "back to normal" button fail for no reason, so it succeeds either way.
- **Expiry** — at `endsAt` the override ends by itself and the thresholds take over. Every override
  expires; there is no "forever".
- **Restart** — overrides are held in memory only. A controller restart comes back following the
  thresholds, which is the safe state: they still protect the tanks.
- **No control-loop restart.** Unlike `config/set`, an override must not restart the control loop or drop
  the relay in passing. Switching to or from an override moves the relay directly to its new state.
- Every relay change the override causes publishes status and is recorded as a relay event, exactly like a
  threshold-driven change.

### rv-monitor

`POST /api/tank-heat/override`

```json
{ "mode": "on", "minutes": 240 }
```

Validation: `mode` in `on`/`off`/`auto`; `minutes` a whole number 1–720, required unless `mode` is `auto`.
Answers with the usual `CommandResult` — confirmed by the `override/set/result` carrying the request's
`requestId`, and on a lost result by re-reading the retained status before saying anything, since QoS 0
can drop it. Refused while the tank source is stale or offline, like every other control.

`RvState.tankHeat` gains:

```ts
override: { mode: 'on' | 'off'; startedAt: string; endsAt: string } | null;
```

---

## 2. Heater on/off and heat level — `hln-diesel-controller`

### New activity: User Control

A new activity, **User Control**, distinct from Manual Override. The difference is who made the change:
Manual Override is someone using the heater's own controls or the app, which the manager cannot see coming;
User Control is someone asking the *manager* to run the heater a particular way, which it then does itself
and keeps watching.

Added to the `activity` values: `minimum | warmUp | hold | manualOverride | faultLockout | disabled |`
**`userControl`**.

### Commands (existing `rv/diesel-heater/command` topic)

| Command | Arguments | Effect |
|---|---|---|
| `setHeater` | `{"on": bool, "heatLevel": 1–4, "minutes": 1–720}` | Starts User Control, or changes it if already in it |
| `releaseUserControl` | — | Ends User Control; normal control resumes |

`heatLevel` is required when `on` is true and ignored when it is false. It is bounded by the existing
`HeatModel.LowestHeatLevel` and `HighestHeatLevel` (1 and 4). `minutes` is required.

Both go through the control loop like `releaseOverride`, so the existing 30 s give-up applies, and both
answer on `command/result` with the request's `requestId`.

### Behavior

- **`on: true`** — the manager turns the heater on at `heatLevel` and holds it there until `endsAt`.
- **`on: false`** — the manager turns the heater off and keeps it off until `endsAt` — **except** that if the
  Cabin falls to the **Minimum Temperature**, User Control ends and normal control resumes, which will heat
  to protect the floor. Turning the heater off is allowed; letting the Cabin go below its floor is not.
- **Refused** during Fault Lockout (clear it first), while disabled, and — for `on: true` — while Rationing,
  since Rationing exists because the Aux Tank cannot be refilled.
- **Replaces** Warm-up and Hold while it lasts; they resume from the plan afterwards. A Manual Override
  still wins: if someone uses the heater's own controls during User Control, that is a Manual Override as
  today.
- **Expiry** — at `endsAt` User Control ends by itself. Every User Control expires.
- **Restart** — not persisted. A manager restart resumes normal control, which is the safe state.

### Status

```jsonc
"activity": "userControl",
"userControl": null,                   // not in User Control
"userControl": {
  "on": true,
  "heatLevel": 3,                      // null when on is false
  "startedAt": "2026-09-21T03:10:00Z",
  "endsAt":    "2026-09-21T05:10:00Z"
}
```

### Events

`userControlStarted` (`on`, `heatLevel`, `endsAt`) and `userControlEnded` (`reason`: `user` | `expired` |
`minimumTemperature` | `manualOverride` | `faultLockout`). Both carry `cabinTemperatureF` like every event.

### rv-monitor

The existing `POST /api/diesel-heater/command` accepts the two new commands:

```json
{ "command": "setHeater", "arguments": { "on": true, "heatLevel": 3, "minutes": 120 } }
{ "command": "releaseUserControl" }
```

Validation mirrors the manager's: `heatLevel` a whole number 1–4 when `on`, `minutes` a whole number 1–720.

- `HeaterProjection` maps `userControl` to the display name **"User Control"**, alongside "Manual Override".
- `HeaterEventSentences` gets sentences for the two new events.
- `RvState.dieselHeater` gains:

```ts
userControl: { on: boolean; heatLevel: number | null; startedAt: string; endsAt: string } | null;
```

---

## 3. Tank temperature fallback — `tank-controller` and rv-monitor

> **Changed 2026-12-16: the two sensors swapped roles.** The controller now acts on **Outside** (34), with
> **Tanks** (33) as the fallback, set by `SensorVRMInstance` and `FallbackSensorVRMInstance`. So `"outside"` is
> the normal state and raises nothing. `"tanks"` warns "Outside sensor not reading — tank heaters using the Tanks
> temperature", and the wall panel marks that reading "backup". `null` is unchanged. The rest of this section is
> the original agreement, with the sensors the other way round.
>
> **Changed 2026-12-29: `bay-freezing` no longer looks at `temperatureSource`.** After the swap it could only fire
> while the controller was on its fallback. It now reads the Tanks sensor directly from the Cerbo
> (`Panel:BaySensorInstance`), whichever sensor the controller acts on.

Added after the integration review. When the tank sensor stops reading, the controller used to act on its last
value forever — and the thresholds do nothing without a reading, so a sensor dying above the on-threshold left
the tanks unheated, unseen, for as long as it was dead. The owner chose a fallback over running the heaters
blind.

### Controller behavior

The controller reads the **Tanks** sensor (its configured `SensorVRMInstance`, 33) as today. When that reading
is not current — none within the staleness window of 2 × (check interval + read timeout), 140 s at the defaults
— it reads a **fallback sensor**, the **Outside** sensor, VRM instance **34** by default, configurable as
`FallbackSensorVRMInstance`. Both come from the Cerbo over Modbus.

| Tanks reading | Outside reading | Acts on | `temperatureSource` |
|---|---|---|---|
| current | — | Tanks, as today | `"tanks"` |
| not current | current | Outside, against the **same** thresholds | `"outside"` |
| not current | not current | **nothing to act on — heat ON** until either returns | `null` |

- **Outside is the conservative proxy.** The tank bay usually sits warmer than outside, so acting on the outside
  reading turns the heaters on sooner. One known exception: an outside sensor in direct sun can read warmer than
  a cold bay. Accepted, and far safer than acting on no reading at all.
- **Both unreadable fails toward heat.** Both sensors come through the Cerbo, so a Cerbo outage loses both. With
  no temperature from either, the relay is switched ON and held on until a reading returns, then the thresholds
  resume. This replaces the old behavior of following a stale value.
- **Overrides use the reading in force.** An "off" override's freeze floor and staleness checks use whichever
  sensor is being acted on. With neither current, an "off" override ends and the heat comes on, as above.
- Switching sources, and falling back to heat, are logged and recorded as relay events like any other change.

### Status

Added to the retained `rv/tank-controller/status`:

```jsonc
"temperatureSource": "tanks",              // "tanks" | "outside" | null (neither current)
"temperatureReadAt": "2026-09-21T03:10:00Z" // UTC time of the reading in force, or null
```

`currentTemperatureF` keeps its current meaning, the last value, for backward compatibility. **rv-monitor must
decide "not reading" from `temperatureSource`, not from `currentTemperatureF`.**

### rv-monitor

- `RvState.tankHeat` gains `temperatureSource: 'tanks' | 'outside' | null` and `temperatureReadAt: string | null`.
- **Panel:** with `"outside"`, the Bay reads as the fallback value, clearly marked as coming from the Outside
  sensor. With `null`, the Bay reads "—" and "not reading", never a stale number, and the card says the heaters
  are on because the temperature is unknown.
- **Alerts (strip, not a wake):** `"outside"` → warn "Tank sensor not reading — using the Outside temperature".
  `null` → warn "Tank temperature unknown — heaters on".
- **`PanelAlarms`:** `bay-freezing` fires only on a `"tanks"` reading. On the fallback or with no reading, the
  bay is **unknown** to it (outside `Knowable`), so it cannot fire on the outside proxy. A cold outside night
  would otherwise wake the panel every night. A dead tank sensor does not wake the tablet: the controller now
  handles it safely by itself, so it goes on the alert strip.

---

## Deltas

Differences between this contract and what was actually built. Every one either tightens safety or fills a
case the contract left open; none loosens a floor.

### Tank controller

**Safety — the ones that matter**
- **"off" ends when the readings stop**, not only at the 33 °F floor. It needs a reading from within the
  staleness window — 160 s at the defaults, see §3's deltas — and ends once there isn't one. The check runs on
  a timer, because a read that times out never reaches the code that acts on readings. As first written it ran
  only when a reading arrived, so a sensor that dropped out left the heat off with no floor for up to 12 hours.
  An independent review caught it before anything shipped.
- **Ending "off" hands control to the fallback or to heat — never to a stale value.** The fix above was not
  enough on its own. The integration review found that ending the override then called the thresholds with
  the *stale* last reading, which at 35 °F kept the relay off indefinitely, with the panel calm and the freeze
  alarm unable to fire. Section 3 closes that: with the Tanks sensor gone the controller falls back to the
  Outside sensor, and with both gone it turns the heat on.
- **"off" is refused without a recent reading**, by the same window — the floor can't be checked without one.
- **The floor hands control back to the thresholds**, as the contract says, rather than forcing heat on. If the
  thresholds are ever set below 33 °F, the relay can stay off after the floor ends an "off" override. That
  exposure belongs to the thresholds and exists without any override.

**Behavior**
- "on"/"off" are refused while the control loop isn't running: before its first start, during the brief restart
  a threshold `config/set` causes, and after stop. "auto" always succeeds.
- An override **survives a threshold `config/set`** and is re-applied when the loop restarts.
- A clean service stop ends any override, so the final retained status shows `override: null`, matching how the
  service comes back.
- A request that fails because the relay or LED can't be switched returns `success:false` and **changes
  nothing** — the previous override and relay state are restored.
- "auto" succeeds once the override has ended even if the relay can't follow yet; the loop applies the
  thresholds at its next reading.

**Wire format**
- `requestId` is echoed only when it is a JSON string; anything else comes back as `null`.
- `minutes` accepts whole-valued numbers (`240.0`), refuses strings; `mode` must be lowercase.
- `startedAt`/`endsAt` are whole seconds. Expiry is timed on the monotonic clock, so a wall-clock correction can
  make `endsAt` and the actual end disagree slightly.
- HTTP `GET /api/status` also carries `override`. rv-monitor takes it from the MQTT status only.

### Tank temperature fallback (§3)

- **Sensor 34 is confirmed as "Outside"**, and 33 as "Tanks", from the Cerbo snapshot.
- **The staleness window is 160 s, not 140 s** — 2 × (interval + 2 × read timeout). A round that misses Tanks
  also reads the fallback, so one bad round can take two 10 s timeouts. At 140 s, a single Cerbo hiccup would
  switch the heat on briefly and end any "off" override. rv-monitor never uses this number: it decides "not
  reading" from `temperatureSource`, so nothing changes on its side.
- **`currentTemperatureF` is the value of the reading in force, not the last value.** While Outside is in force
  it carries the Outside value. With neither current it keeps the last value, as §3 says. This deviation is what
  makes the two sides agree: rv-monitor shows `currentTemperatureF` whenever the source is not null, so under §3
  as written it would have shown a stale Tanks value labeled as Outside.
- **Outside is read in every round where Tanks fails**, not only once Tanks has gone stale. So Outside is already
  current at the changeover, and the heat doesn't switch on in between.
- **Start-up allowance.** When the loop starts it waits for its first round of readings, or at most one
  staleness window, before falling back to heat. This keeps every restart and threshold edit from switching the
  heat on and off. `temperatureSource` is `null` for those first moments, so the panel can briefly show "heaters
  on" before they actually are. That lasts one reading interval normally, and up to 160 s only if the readings
  are also failing, in which case the heat does come on.
- **The timer cannot spin.** It is never armed for less than 1 s, and it is disarmed when nothing is pending,
  such as while the heat is on for want of a reading. The earlier version's self-re-arming 0 ms timer pinned
  about 3 CPU cores; a no-spin test now steps the clock one second at a time for 30 minutes and allows at most
  3 firings.
- An **unused `AmbientTempSensorVRMInstance: 34`** already existed in the controller's `appsettings.json`, with a
  comment describing another purpose. It was left untouched. It and `FallbackSensorVRMInstance` both point at 34,
  which is worth tidying once it's clear what the old one was for.

### Diesel heater manager

**Safety**
- **Running User Control ends at the Minimum Temperature** (reason `minimumTemperature`) when its Heat Level is
  below the one normal control would run there. The contract said it held the chosen level until `endsAt`, which
  let a low level fail to hold the floor on a cold night. The owner chose this. The comparison reuses normal
  control's own level choice, so it stays exact during a Warm-up, whose plan may heat at 2 or 3.
- **`setHeater` with `on: true` is refused** at or below the Minimum when the level is below normal control's,
  with a message naming the level the service heats at. Asking for as much heat as normal control would give,
  or more, is always accepted and never undone.
- **User Control that keeps the heater off ends when the Cabin Temperature is unknown** — new reason
  `cabinUnavailable`. Checked on every decision (at least every 15 s), not only on new readings.
- **`setHeater` with `on: false` is refused** when the Cabin is at or below the Minimum, or its temperature is
  unknown.

**Behavior**
- New `userControlEnded` reason `rationing`: User Control that runs the heater ends when Rationing starts.
- `setHeater` during a **Manual Override is accepted**, not refused: it ends the override
  (`manualOverrideEnded`, reason `user`) and takes over.
- `releaseUserControl` with nothing to release succeeds, with no event.
- Disabling the service ends User Control with reason `user`.
- Changing an active User Control raises another `userControlStarted` with no `userControlEnded` between, and
  resets `startedAt`.
- `heatLevel` is an explicit `null` when off, in the status and the events.
- The manager's error messages start lowercase, like its existing ones.
- **A claimed command is always answered.** Each queued command is claimed exactly once, with a
  compare-and-swap, so it either runs and reports its own outcome or is canceled and never runs — never both.
  A claimed command that then throws is still answered: "had no effect" when it failed before committing,
  "whether it took effect is unknown" when it failed partway through.
- **Known limitation — that "unknown" arrives as `success: false`.** `command/result` carries only `success` and
  `error`, and a field was not added so as to leave the MQTT contract unchanged. rv-monitor shows any
  `success: false` under "Not applied", so in this case the heading and the text beneath it disagree: the text
  correctly says the outcome is unknown. It only happens when the manager hits an internal exception mid-commit,
  in practice a bug. The clean fix is an optional `unknown: true` on `command/result` that rv-monitor reads as
  "Not confirmed". It is backward compatible, since older readers ignore the field.

### rv-monitor

- Stricter than the contract: the override endpoint rejects unknown fields and uppercase modes, and an override
  or User Control with a missing timestamp or unknown mode is not shown at all.
- `setHeater` with `on: false` sends `"heatLevel": null` rather than omitting it.
- **A tank status with no `temperatureSource` key is read as `"tanks"`**, not as no reading. A controller that
  predates §3 omits the key, and reading that as `null` would put "heaters on, temperature unknown" on every screen
  for as long as rv-monitor ran ahead of the controller. A missing key therefore keeps today's behavior. An
  explicit `null` still means no reading, and an unrecognized value is also read as `null`, rather than guessing
  which sensor it meant.
- Controller refusals are shown as sentences: first letter capitalized, a final period, and several errors
  joined as "A. B." — done once in rv-monitor, where a device's words become a command result, rather than in
  each controller.
- A lost reply is settled by re-reading the retained status, and counts as applied only if it shows the change;
  otherwise the outcome is "unknown", never "failed". A dropped browser connection or an HTTP 5xx is likewise
  "unknown" — this now applies to the older controls too.
