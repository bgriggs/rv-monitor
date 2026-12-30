# Wall panel

The tablet mounted by the door: a Samsung Galaxy Tab A9+ (11", 1920 × 1200), landscape, permanently
powered, showing [`/panel`](../web/src/app/screens/panel/panel.ts) and nothing else — ever.

"Nothing else, ever" is the requirement this document exists to satisfy. It is not a setting someone can
tap their way out of: it is Android's **Lock Task Mode**, which the OS grants only to an app provisioned as
**Device Owner**. Once that is in place the tablet boots straight into the dashboard, Home and Recents do
nothing, the status bar is gone, and the app cannot be uninstalled. Getting out takes the admin password.

A native app would use the same two OS mechanisms and need the same provisioning, so it would buy no extra
lock-down — which is why the panel is a route in the existing Angular app rather than a second UI to keep
in step with this one.

## 1. Before you start

What actually blocks Device Owner is **accounts on the device**, not the setup wizard. This is worth
knowing because most write-ups tell you to factory reset first, and on this hardware that turned out to be
unnecessary.

Checked on the RV's own Tab A9+ (SM-X210), which took Device Owner with the setup wizard long since
finished:

```
device_provisioned : 1      # setup wizard completed
user_setup_complete: 1      # ditto
accounts           : none   # this is the one that matters
```

So: remove every account under **Settings → Accounts** and try. Only factory reset if it refuses — and if
it does, provision before finishing the setup wizard. Either way the tablet keeps its apps and data;
Device Owner grants privileges, it does not wipe anything.

## 2. Provision Fully Kiosk Browser as Device Owner

[Fully Kiosk Browser](https://www.fully-kiosk.com/en/) — €7.90 one time, per device. Every feature below
that matters (Kiosk Mode protection, Device Owner settings, Remote Admin) is PLUS-only, but all PLUS
features are unlimited free to try, so prove the lockdown holds before paying.

Provision over ADB. There is no ready-made provisioning QR code on Fully's site — the QR method that
fills search results belongs to a different product, Kiosk Browser by ProCoIT (`com.procoit.kioskbrowser`),
and its component name will not work here.

Do not copy a `de.ozerov.fully/...` component string out of a blog post either. Get it from the installed
APK, which cannot be out of date:

```bash
# 1. Setup wizard done, NO Google account added, USB debugging on
#    (Settings → About tablet → Software information → tap Build number seven times)
adb devices                      # confirm the tablet is listed

# 2. Sideload Fully, because the Play Store would need the account we must not add
adb install fully-kiosk.apk

# 3. Ask the APK for its own device admin receiver
adb shell cmd package query-receivers -a android.app.action.DEVICE_ADMIN_ENABLED | grep -i ozerov

# 4. Set it. On v1.61.3 the receiver is DeviceOwnerReceiver — NOT the .MyDeviceAdminReceiver that
#    guesswork suggests, and not .MyDeviceAdmin / .MyDeviceAdmin2, which are the plain-admin receivers
#    the same package also registers. Use whatever step 3 actually printed.
adb shell dpm set-device-owner de.ozerov.fully/.DeviceOwnerReceiver
```

Step 4 prints `Success: Device owner set to package de.ozerov.fully/.DeviceOwnerReceiver`. If it refuses,
go back to §1: the usual cause is an account still on the device.

Then verify the grant actually landed, rather than trusting that message:

```bash
adb shell dumpsys device_policy | grep -A4 "Device Owner:"
```

```
Device Owner:
  admin=ComponentInfo{de.ozerov.fully/de.ozerov.fully.DeviceOwnerReceiver}
  package=de.ozerov.fully
  isOrganizationOwnedDevice=true
  User ID: 0
```

And in the app: **Settings → Device Owner Settings** should be available rather than grayed out. If it is
grayed out, provisioning did not take and everything below is cosmetic.

If any `adb` command answers `more than one device/emulator`, the tablet has re-enumerated on the USB bus.
Pin every command to it with `adb -s <serial> …`, taking the serial from `adb devices`.

Samsung's own [Knox Configure](https://www.samsungknox.com/en/solutions/it-solutions/knox-configure) is the
other supported route on this hardware, but it is a paid enterprise service and ADB is free.

## 3. Fully Kiosk settings

| Where | Setting | Value |
|---|---|---|
| Web Content | Start URL | `http://192.168.10.190/panel` |
| Web Content | Auto Reload on Idle / on connection error | on |
| Device Management | Launch on Boot | on |
| Device Management | Keep Screen On | **off** — see Power below |
| Device Management | Screen Orientation | Landscape |
| Kiosk Mode | Enable Kiosk Mode | on |
| Kiosk Mode | Set as Home App (launcher) | on |
| Kiosk Mode | Disable Home / Recents / status bar | on |
| Kiosk Mode | Kiosk Exit Gesture + PIN | set a PIN you will not forget |
| Device Owner | Lock Task Mode | on |
| Motion Detection | Enable Visual Motion Detection | **off** — see Power below |
| Screensaver | Screensaver Timer | 120 s |
| Screensaver | Screensaver Brightness | 5 (of 255, about 2 %) |
| Screensaver | Screensaver Wallpaper URL | `http://192.168.10.190/panel` |
| Power Settings | Screen Off Timer | 1800 s (30 min) |
| Power Settings | Prevent from Sleep while Screen Off | on |
| Remote Admin | Enable Remote Administration | on |
| Remote Admin | Remote Admin password | set one — it is what the server authenticates with |

**Set the Kiosk Exit PIN before enabling Kiosk Mode.** With Lock Task Mode active and no PIN set, the way
back out is a factory reset — which is exactly what provisioning without one just saved you.

Setting Fully as the **home launcher** is the single most valuable one after Device Owner: with no home
screen to return to, the Home button has nowhere to go even before lock task is considered.

Device Owner only grants the *permission* to lock the tablet down. Nothing above is in force until Kiosk
Mode and Lock Task Mode are switched on here.

A screen lit 24/7 is a load the panel does not need to be, and on this tablet it was more than the charger
could cover. The screensaver below fixes it — and camera motion detection, which sounds like it should help,
turned out to be what defeated it. See Power.

### Power — the tablet will not keep up without this

Learned the hard way. With **Keep Screen On** enabled and **no screensaver timer**, the screen ran at full
brightness around the clock and the tablet sat at **45 % while plugged in** — losing ground against its own
charger. An 11" screen lit continuously draws roughly 3–5 W, which a 5 W phone charger cannot cover.

Three things together fix it:

- **Keep Screen On off**, and a **screensaver timer**, as in the table. Pointing the screensaver at the panel
  URL rather than leaving it black means the dimmed screen still shows the dashboard: readable at a glance,
  at a fraction of the power, and a touch brings it back to full brightness.
- **Camera motion detection off.** This is the one that is easy to get wrong. Motion keeps the screen awake,
  so in a space that is occupied for most of the day the panel never dims at all — the camera defeats the
  screensaver exactly when you are there to notice the drain, and runs continuously at 5 fps besides. Two
  related settings made it worse before it was switched off: **Still Faces** counted a motionless person as
  motion, and **stop screensaver on movement** used the accelerometer, which a coach trips every time someone
  walks through it. Leave motion detection on only if the panel is somewhere nobody sits.
- **A 15 W charger** (9 V) and a short, thick cable. Even with the screen dimmed, a weak supply loses ground
  every time someone uses the panel.

Measured on the real tablet: with motion detection on and someone in view, it never dimmed, through a 90 and
a 40 sensitivity. With it off, it reached the screensaver in 150 s and dropped from brightness 71 to 20.
That was still too bright at night, so it is now 5. The scale is 0–255, not a percentage: 20 was already
about 8 %. To try a new level over Remote Admin, `setStringSetting` it, then `stopScreensaver` followed by
`startScreensaver`. Calling `startScreensaver` while the screensaver is already running puts the brightness
back to the normal level instead of applying the new one.

Even dimmed, the charger in use only held the battery level and never charged it back. So after 30 minutes
without a touch, the screen now turns off completely. With the screen off a touch may not wake it; press the
power button to wake it. Alarms still wake it — `screenOn` works from a screen that is off (tested on the
real tablet). **Prevent from Sleep while Screen Off** keeps Wi-Fi and the Remote Admin server answering
while the screen is off; without it the tablet could sleep and the server's wake call would never arrive.

The dashboard sends `stopScreensaver` before it wakes the tablet for an alarm, because turning the screen on
does **not** undo the screensaver's dimming: without it an alarm lights the panel at 2 % brightness, in the
dark, at the one moment it has to be readable. The quiet refresh after a deploy deliberately does not, so a
deploy never lights a dimmed panel.

## 4. Android settings

- **Settings → Battery → More battery settings → Protect battery** — caps charging at 85 %. The tablet
  lives on the charger forever, and this is what stops the battery swelling and pushing the screen off its
  mount. Do this one even if you skip everything else on this list.
- **Developer options → Stay awake: off.** It keeps the screen on whenever the tablet is charging, which on
  a permanently-plugged panel means always. An earlier version of this document recommended turning it on,
  which was wrong — though it was not what drained this tablet, as it was never actually enabled.
- Give the tablet a **static DHCP lease**. The server reaches it by address; a new lease silently ends the
  wake-ups.

## 5. Let the dashboard wake it

Put the whole `Panel` configuration in `/etc/rv-monitor.env` on the server, not in `appsettings.json`.
Two reasons, and both of them bite: the password would otherwise be committed to git, and
`appsettings.json` ships *inside* the published build, so anything hand-edited there is overwritten by the
next deploy. `/etc/rv-monitor.env` lives outside the deploy folder, is already loaded by
[the systemd unit](../deploy/rv-monitor.service), and survives every deploy.

```bash
sudo tee /etc/rv-monitor.env >/dev/null <<'EOF'
Panel__Enabled=true
Panel__Host=192.168.10.60
Panel__Password=the-remote-admin-password
EOF
sudo chmod 600 /etc/rv-monitor.env
sudo systemctl restart rv-monitor
```

`Panel__Host` is the tablet's static lease. The double underscore is how .NET maps an environment variable
onto a config section, so `Panel__Host` sets `Panel:Host`.

Everything else has a working default in
[`appsettings.json`](../src/RvMonitor.Server/appsettings.json), listed there so it can be found — change
those in the repo and redeploy, since they are the same for any RV:

```jsonc
"PanelUrl": "http://192.168.10.190/panel",  // what the tablet is told to load
"Speak": true,                               // say the alarm as well as showing it
"FreezingF": 32,        // at or below this, a water temperature wakes the panel
"BaySensorInstance": 33, // the Tanks sensor's number on the Cerbo; update it if the tag is re-paired
"ClearMarginF": 2,      // how far a reading must recover before its alarm re-arms
"CabinMarginF": 5,      // how far under its Minimum Temperature the Cabin must fall
"TimeoutSeconds": 8     // how long one wake may take in total
```

The dashboard never logs the password: its HTTP client is registered with the factory's request logging
removed, because Fully takes the password in the query string and the default handler would write the
whole URI to the journal.

[`PanelWakeService`](../src/RvMonitor.Server/Panel/PanelWakeService.cs) then watches the composed state and,
on the way in to any of the conditions in [`PanelAlarms`](../src/RvMonitor.Server/Panel/PanelAlarms.cs),
turns the screen on, loads `/panel?focus=<area>` so the relevant card is ringed, and says the alarm out
loud.

What it wakes for, and nothing else. The starter battery is deliberately absent: it is a morning problem —
nobody drives at 2 am — and on this RV its sense wire reads about 0 V, so it stands permanently. It shows on
the dashboard's alert strip instead.

| Condition | Rings |
|---|---|
| Tank bay at 32 °F or below, read directly from the Tanks sensor | Freeze protection |
| Water line at 32 °F or below | Freeze protection |
| Cabin 5 °F or more under its Minimum Temperature | Diesel heater |
| Diesel heater in Fault Lockout | Diesel heater |
| Fuel pump fail-safe latched | Aux tank |
| Generator reported an error | — |

Six rules keep it from being switched off in irritation:

- **Once per condition, but never once per attempt.** It fires on the way in and not again until the
  condition clears. An alarm that re-announced itself every thirty seconds would be disabled inside a
  week, and then it would not be there on the night it mattered. A wake the tablet did not take, though,
  has told nobody: those are retried at 30 s, 2 min, 5 min and then every 15 minutes for as long as the
  condition stands, so a tablet that was asleep or unplugged still gets the alarm when it comes back.
- **Only live readings.** A source that has gone stale or offline is not believed. Waking someone over a
  number that stopped updating an hour ago sends them to act on something that is no longer true.
- **Implausible readings are discarded, not announced.** A one-wire sensor that has lost its bus reports
  a sentinel like -127 °F. Anything outside -40 °F to 200 °F is a broken sensor rather than a frozen tank,
  and waking the coach to announce it is how everyone learns to ignore the panel.
- **A stale source is not a cleared alarm.** The tank and circulation controllers publish every 60 s and
  go stale after 150 s, so one Wi-Fi hiccup is two missed publishes. The Cerbo, which the
  tank bay and generator alarms read, goes stale after 30 s. While a source cannot be read its
  alarms are held exactly as they were, rather than being forgotten and re-announced on the next reading.
- **Only the bay's own sensor speaks for the bay.** The outside air is under freezing most winter nights, which
  would otherwise wake the coach every one of them. The alarm reads the Tanks sensor straight from the Cerbo,
  whichever sensor the tank controller is acting on, so it also works with that controller down. If the Tanks
  sensor is disconnected, or its reading is more than 30 minutes old, the bay is unknown and the alarm is held.
  **If the Tanks tag is re-paired, check `BaySensorInstance`:** with the wrong number the alarm is silent, and
  nothing on screen says so.
- **A restart does not repeat itself — for twelve hours.** Delivered alarms are kept in
  `/var/lib/rv-monitor/panel-wake.json` (systemd's `StateDirectory`, which a deploy never touches), so a
  deploy or reboot does not re-announce what was already said. Only deliveries from the last 12 hours
  (`RestoreWindowHours`) are honored. That bound is the important part: a delivery is only ever forgotten
  once its condition can be seen to have cleared, so one whose sensor then went quiet would otherwise be
  carried from restart to restart indefinitely — and silence the same alarm months later. Re-announcing
  once after twelve hours is the safe side of that trade.
- **Hysteresis on the way out.** A temperature has to rise more than 2 °F above its threshold before
  the alarm re-arms, so a sensor resting on the line cannot wake the coach every time it wobbles.

Leaving `Enabled: false` is fine and is the default — the panel still works, it just will not wake itself.

## 6. Check it holds

1. Reboot the tablet. It should come up in the dashboard with no launcher, no status bar and no browser
   chrome, without anyone touching it.
2. Press Home and Recents. Nothing should happen.
3. Pull down from the top. No status bar.
4. Unplug rv-server. The panel should show its own "feed lost" state and reconnect by itself when the
   server returns — [`StateService`](../web/src/app/core/state.service.ts) retries indefinitely.
5. With the server running, prove the wake path end to end without waiting for winter:

   ```bash
   curl "http://<tablet>:2323/?cmd=screenOn&password=<pw>&type=json"
   curl "http://<tablet>:2323/?cmd=loadUrl&url=http%3A%2F%2F192.168.10.190%2Fpanel%3Ffocus%3Dfreeze&password=<pw>&type=json"
   ```

   The screen should come on with the Freeze protection card ringed in red.

## Updating things later

### The dashboard

```powershell
.\deploy\deploy.ps1
```

That is the whole process — the tablet needs nothing. [`deploy.ps1`](../deploy/deploy.ps1) builds the
Angular app into `wwwroot`, publishes a self-contained build, uploads it beside the running one, and swaps
it in under `systemd-run` so a dropped SSH connection cannot leave it half done. If the new build does not
stay up, [`swap.sh`](../deploy/swap.sh) puts the old one back.

**The tablet reloads itself.** This matters more than it looks. The browser holds the JavaScript bundle it
loaded whenever it last reloaded, and the state feed reconnects by itself after the server restarts — so a
panel running last month's code against this month's server looks perfectly healthy, and would stay that
way for weeks. `PanelWakeService` therefore reloads the tablet shortly after every start, quietly: no
screen-on, no speech, because a deploy is not an alarm and nobody should be woken by one. It keeps trying
for two minutes, which covers the tablet still booting when the whole RV is powered up, then gives up and
logs that it did.

If the panel is not configured, or the tablet was off for those two minutes, reload it by hand:

```bash
curl "http://<tablet>:2323/?cmd=loadStartUrl&password=<pw>&type=json"
```

A rollback restarts the service too, so the tablet follows the build backwards without being touched.

### Fully Kiosk Browser

Install the newer APK over the top, keeping the same package and signing key: settings and PLUS license
survive, and **Device Owner survives too** — it is bound to the package, not the version, so an update
never means reprovisioning. Only an uninstall would lose it, and Device Owner is what blocks uninstalling.

Three ways in, easiest first: Fully's own **APK Files to Install** setting, which on Device Owner installs
silently; Fully Cloud if you ever run more than one of these; or sideloading the APK from
[fully-kiosk.com](https://www.fully-kiosk.com/en/) over ADB. The Play Store is not a practical route: a
Device Owner tablet is provisioned with no Google account, and with Fully as the home launcher you would
have to leave kiosk mode with the PIN to get at it anyway.

Read the changelog before updating. This tablet is load-bearing for freeze protection in winter, and there
is no reason to take a new version in December.

### Android

Samsung will offer OTA updates as usual, and taking them is fine: Fully relaunches on boot, so the panel
comes back by itself after the reboot. Do it deliberately rather than overnight — an OS update is the one
event that can reset Accessibility or battery-optimization permissions Fully relies on, so check the panel
afterwards. Device Owner itself is not affected.

## Getting back out

The Kiosk Exit Gesture and PIN from step 3. Without it, a factory reset — which is also the only way to
remove Device Owner. That is the point of the thing, but it is worth knowing before you mount it to a wall.
