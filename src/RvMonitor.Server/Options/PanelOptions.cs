namespace RvMonitor.Server.Options;

/// <summary>
/// The wall tablet by the door. It runs Fully Kiosk Browser, which exposes a Remote Admin REST interface
/// on port 2323, and this is what lets the dashboard wake it and put the right screen in front of whoever
/// gets up. Disabled by default: it needs the tablet's address and Remote Admin password, and a panel
/// that cannot be reached must not become a source of log noise on every alarm.
/// </summary>
public sealed class PanelOptions
{
    public const string Section = "Panel";

    public bool Enabled { get; set; }

    /// <summary>The tablet's address. Give it a static DHCP lease — this is how it is reached.</summary>
    public string Host { get; set; } = "";

    public int Port { get; set; } = 2323;

    /// <summary>Fully Kiosk's Remote Admin password. Without it every command is refused.</summary>
    public string Password { get; set; } = "";

    /// <summary>
    /// What the tablet is told to load. It is the dashboard's own address as the tablet sees it, which
    /// the server cannot work out for itself on a multi-homed host, so it is configured rather than guessed.
    /// </summary>
    public string PanelUrl { get; set; } = "http://192.168.10.190/panel";

    /// <summary>Speak the alarm as well as showing it. It is the difference between waking and being seen.</summary>
    public bool Speak { get; set; } = true;

    /// <summary>At or below this, a water temperature is worth waking someone for.</summary>
    public double FreezingF { get; set; } = 32;

    /// <summary>
    /// The Cerbo temperature instance of the sensor in the tank bay, "Tanks". The bay alarm reads this one
    /// directly, whichever sensor the tank controller is acting on. The number can change when a tag is
    /// re-paired, and the bay alarm is silent until this matches it again.
    /// </summary>
    public int BaySensorInstance { get; set; } = 33;

    /// <summary>
    /// How far a reading must recover before its alarm re-arms. Without it a sensor sitting on the
    /// threshold would wake the tablet every time it wobbled by a tenth of a degree.
    /// </summary>
    public double ClearMarginF { get; set; } = 2;

    /// <summary>
    /// How far under its Minimum Temperature the Cabin must fall before the panel treats it as the
    /// heater manager losing rather than working. A degree or two under is the hysteresis band.
    /// </summary>
    public double CabinMarginF { get; set; } = 5;

    /// <summary>
    /// Where the delivered alarms are kept, so a restart does not announce a standing one again. Empty
    /// means a sensible per-user path. It must sit OUTSIDE the deploy folder: a deploy moves that folder
    /// aside wholesale, which would throw the file away on the very restarts this exists for.
    /// </summary>
    public string StateFile { get; set; } = "";

    /// <summary>
    /// How old a saved delivery may be and still be honored after a restart. A deploy restarts in seconds,
    /// so this only has to outlast that; anything older is dropped and may be announced once more. Kept
    /// short because the alternative is worse: a delivery honored indefinitely can silence a real alarm.
    /// </summary>
    public double RestoreWindowHours { get; set; } = 12;

    /// <summary>
    /// How long one whole wake may take, across all four of its commands. Raised from 5 when stopping the
    /// screensaver became one of them: a tablet that answers slowly after hours dimmed could otherwise spend
    /// the budget before the card loads, and the spoken alarm is the part most often dropped.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 8;
}
