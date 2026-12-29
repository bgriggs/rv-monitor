# Status — overnight build, 2026-09-16

The dashboard is deployed and live at **http://rv-server/**, reading all five systems. It also pings the Emporia
energy monitor and raises an alert when that drops off the network.

## What works

| | |
|---|---|
| Backend | ASP.NET Core on .NET 10, five MQTT sources → one `RvState`, pushed over SignalR |
| Frontend | Angular 22 (zoneless, signals), all nine screens from the design handoff |
| Deploy | `systemd` unit on rv-server, port 80, self-contained `linux-x64`, enabled at boot |
| Tests | 97 xUnit + 25 Vitest — projections, staleness, the fuel-pump derivations, request validation, formatting, alert rules and the confirmation flow |

Four independent reviews ran over this work (two on the backend sources, one on the command layer, one on
the frontend). Their findings are applied; the ones worth knowing about are in the notes below.

**Verified against the real hardware:** every source online; battery, solar, inverter, AC, generator,
all eight Ruuvi sensors, both freeze-protection controllers, the fuel pump and the heater manager.

**Control paths exercised tonight** (settings only, as agreed):
- Circulation stage settings — written with their current values, accepted by the controller.
- Heater manager settings — written with their current values, accepted (request-ID correlation confirmed).

**Built but deliberately not fired** (equipment): generator start/stop, transfer pump ON/OFF/AUTO, and the
heater commands (Release, Clear Fault Lockout, End Hold, Away, fuel measurement, reset). The paths are
implemented, guarded and unit-tested; they want a person watching the equipment the first time.

## Worth knowing before you use it

1. **The generator's Stop may not hold.** If a run was started by an auto-start condition, clearing the
   manual flag does not end it; the dialog says so, and the backend reports it rather than claiming success.
2. **A manual pump run is bounded at 2 min 30 s** by the backend, which sends OFF itself — the controller
   latches a fail-safe at four minutes that only a physical power cycle clears. Only runs started from the
   dashboard are policed; one started at the controller's own page is left alone.
3. **The tank heater's sensor name is derived from the temperature it reports**, not from a setting we
   assume. Right now it reads "Tanks", which means the change you made has taken effect.
4. **Nothing on screen is ever a guess.** A value a device does not report shows an em dash, and a stale or
   offline source turns violet with a banner and disables its controls.

## Two design controls I did not build

The design's Overview heater card offers a direct heater on/off and a Heat Level 1–4 selector. The heater
manager owns the heater and its MQTT contract has no command for either — and working the heater by hand is
exactly what it treats as a Manual Override, which pauses Minimum Temperature protection until midnight.
Shipping buttons that either lie or sabotage the manager seemed worse than leaving them out, so the card
carries the Wake Target time and the Away switch instead, both of which are real settings.

If you do want them, the honest way is to add a command to the manager (say `runNow(heatLevel, minutes)`)
that it executes itself, rather than reaching around it.

## Fix-ups found in the other systems

Unchanged from [PLAN.md §9](PLAN.md), still open:
- The SmartShunt's starter-battery alarm stands at 0.0 V (it is the first alert pill on every screen).
- The generator's feedback digital input reads "Running" while it is stopped.
- The Ruuvi in the diesel heater compartment has a low battery.
- ~~The heater-pump ESP32's firmware includes two commits that were never pushed to GitHub.~~ Pushed; GitHub matches what's flashed.

## Next

- Phase 7 in [DEV-PLAN.md](DEV-PLAN.md): history charts and alert rules. The design already shows the
  24-hour charts as a dashed "PLANNED" placeholder, so the screens are complete without them.
- Exercise the equipment controls with someone watching.
- `CommandService` and the run limiter have no tests of their own yet: they need the sources behind an
  interface before they can be faked. The pump-run arithmetic they depend on is covered by
  `FuelPumpTrackerTests`, and the request validation by `ValidationTests`.
- The tank controller's relay events still show `76 °F` readings from before the sensor change, since
  they were recorded while it followed the inverter compartment.
