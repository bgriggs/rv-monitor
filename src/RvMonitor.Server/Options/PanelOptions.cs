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
    /// How far a reading must recover before its alarm re-arms. Without it a sensor sitting on the
    /// threshold would wake the tablet every time it wobbled by a tenth of a degree.
    /// </summary>
    public double ClearMarginF { get; set; } = 2;

    /// <summary>
    /// How far under its Minimum Temperature the Cabin must fall before the panel treats it as the
    /// heater manager losing rather than working. A degree or two under is the hysteresis band.
    /// </summary>
    public double CabinMarginF { get; set; } = 5;

    /// <summary>How long to give the tablet before giving up on a command.</summary>
    public int TimeoutSeconds { get; set; } = 5;
}
