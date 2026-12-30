using RvMonitor.Server.Model;
using RvMonitor.Server.Options;
using RvMonitor.Server.Sources;

namespace RvMonitor.Server.Panel;

/// <summary>
/// One reason to wake the tablet.
/// </summary>
/// <param name="Key">Identifies the condition, so it fires once on the way in and not again until it clears.</param>
/// <param name="Area">The panel card to ring, or empty when the thing has no card of its own.</param>
/// <param name="Headline">What is written to the log.</param>
/// <param name="Spoken">What the tablet says out loud. A whole sentence: it is heard once, in the dark.</param>
public sealed record PanelAlarm(string Key, string Area, string Headline, string Spoken);

/// <summary>
/// Which conditions are worth waking the tablet for. This is deliberately a much shorter list than the
/// dashboard's alert strip: the strip is read by someone already looking at it, while this turns a screen
/// on in a dark RV at 2 am. Anything that can wait until morning does not belong here.
///
/// The starter battery is the example of what does not belong. It is a morning problem — nobody drives at
/// 2 am — and on this RV its sense wire reads about 0 V, so the alarm stands permanently and announced
/// itself on every restart until it was taken off this list. It still shows on the dashboard's alert strip.
///
/// Three rules keep it honest. A reading is only believed while its source is online, because waking
/// someone over a number that stopped updating an hour ago sends them to act on something that is no
/// longer true. A temperature has to recover past a margin before its alarm re-arms, so a sensor resting
/// on the threshold cannot wake the coach every time it wobbles. And an implausible reading is discarded
/// rather than announced — a disconnected one-wire sensor reports something like -127 °F, and "the tank
/// bay is at -127 degrees" is a broken sensor, not a frozen tank.
/// </summary>
public static class PanelAlarms
{
    private const string GeneratorError = "generator-error";
    private const string PumpFailsafe = "pump-failsafe";
    private const string HeaterLockout = "heater-lockout";
    private const string CabinCold = "cabin-cold";
    private const string BayFreezing = "bay-freezing";
    private const string LineFreezing = "line-freezing";

    /// <summary>The range a real temperature sensor in an RV can report. Outside it, the sensor is broken.</summary>
    private const double PlausibleLowF = -40;
    private const double PlausibleHighF = 200;

    /// <summary>
    /// How old the bay sensor's reading may be. The Cerbo is asked to send only changes, so a steady sensor
    /// is legitimately quiet for minutes at a time; this is well clear of that, and catches a tag that has
    /// dropped off Bluetooth without the Cerbo marking it disconnected. The age counts from when the value
    /// arrived here, so a reconnect to the Cerbo starts it again.
    /// </summary>
    private static readonly TimeSpan BayReadingGoodFor = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The conditions that can be judged right now: their source is online and the readings they need are
    /// present. Everything else is unknown rather than clear, which is the distinction that stops a source
    /// going briefly stale from being mistaken for an alarm ending.
    /// </summary>
    public static IReadOnlySet<string> Knowable(RvState state, PanelOptions options)
    {
        var keys = new HashSet<string>();

        if (IsOnline(state, SourceKeys.Victron))
        {
            keys.Add(GeneratorError);
        }

        if (IsOnline(state, SourceKeys.FuelPump))
        {
            keys.Add(PumpFailsafe);
        }

        if (IsOnline(state, SourceKeys.DieselHeater))
        {
            keys.Add(HeaterLockout);

            if (state.DieselHeater?.Cabin?.TemperatureF is { } cabin
                && state.DieselHeater.Settings is not null
                && Plausible(cabin))
            {
                keys.Add(CabinCold);
            }
        }

        // The bay is judged by its own sensor, read straight from the Cerbo and never through the tank
        // controller. The controller acts on the Outside sensor, which is under freezing most winter nights and
        // would wake the coach on every one of them. Reading it directly also means the alarm still works with
        // the controller down, which is when the bay is most likely to freeze.
        if (BayTemperature(state, options) is not null)
        {
            keys.Add(BayFreezing);
        }

        if (IsOnline(state, SourceKeys.Circulate) && Plausible(state.Circulate?.TempF))
        {
            keys.Add(LineFreezing);
        }

        return keys;
    }

    /// <summary>
    /// Everything standing right now. Pure, so the rules can be tested without a tablet or a clock.
    /// Only conditions <see cref="Knowable"/> agrees can be judged are considered, so the two can never
    /// disagree about whether silence means "clear" or "no idea".
    /// </summary>
    /// <param name="alreadyStanding">
    /// The keys that fired and have not cleared, which is what widens the clear threshold.
    /// </param>
    public static IReadOnlyList<PanelAlarm> Standing(
        RvState state,
        PanelOptions options,
        IReadOnlySet<string> alreadyStanding)
    {
        var knowable = Knowable(state, options);
        var alarms = new List<PanelAlarm>();

        if (knowable.Contains(GeneratorError) && state.Generator?.State == "Error")
        {
            alarms.Add(new PanelAlarm(
                GeneratorError,
                "",
                "Generator reported an error",
                "The generator reported an error instead of starting."));
        }

        if (knowable.Contains(PumpFailsafe) && state.FuelPump?.Failsafe == true)
        {
            alarms.Add(new PanelAlarm(
                PumpFailsafe,
                "fuel",
                "Fuel pump fail-safe has latched",
                "The fuel pump fail-safe has latched. The aux tank cannot be refilled until the controller is "
                + "power cycled."));
        }

        if (knowable.Contains(HeaterLockout) && state.DieselHeater?.Activity == "Fault Lockout")
        {
            alarms.Add(new PanelAlarm(
                HeaterLockout,
                "heater",
                "Diesel heater is in Fault Lockout",
                "The diesel heater has stopped itself and is in fault lockout. Nothing is protecting the "
                + "cabin temperature."));
        }

        // The manager is meant to hold this floor, so falling well under it means it is losing, not working.
        if (knowable.Contains(CabinCold)
            && state.DieselHeater?.Cabin?.TemperatureF is { } cabinF
            && state.DieselHeater.Settings?.MinimumTemperatureF is { } minimumF
            && Below(cabinF, minimumF - options.CabinMarginF, options, alreadyStanding, CabinCold))
        {
            alarms.Add(new PanelAlarm(
                CabinCold,
                "heater",
                $"Cabin is {cabinF:0.0} °F, under its {minimumF:0.0} °F Minimum Temperature",
                $"The cabin is down to {cabinF:0} degrees, under its minimum of {minimumF:0}."));
        }

        if (knowable.Contains(BayFreezing) && BayTemperature(state, options) is { } bay
            && Below(bay, options.FreezingF, options, alreadyStanding, BayFreezing))
        {
            alarms.Add(new PanelAlarm(
                BayFreezing,
                "freeze",
                $"Tank bay is {bay:0.0} °F",
                $"The tank bay is at {bay:0} degrees. The holding tanks are freezing."));
        }

        if (knowable.Contains(LineFreezing) && state.Circulate?.TempF is { } line
            && Below(line, options.FreezingF, options, alreadyStanding, LineFreezing))
        {
            alarms.Add(new PanelAlarm(
                LineFreezing,
                "freeze",
                $"Water line is {line:0.0} °F",
                $"The water line is at {line:0} degrees and is freezing."));
        }

        return alarms;
    }

    private static bool IsOnline(RvState state, string key) =>
        state.Sources.TryGetValue(key, out var health) && health.Status == SourceHealth.Online;

    /// <summary>The tank bay's own reading, or null when it cannot be believed right now.</summary>
    private static double? BayTemperature(RvState state, PanelOptions options)
    {
        if (!IsOnline(state, SourceKeys.Victron))
        {
            return null;
        }

        var id = $"temperature/{options.BaySensorInstance}";
        var sensor = state.Temperatures.FirstOrDefault(candidate => candidate.Id == id);

        return sensor is { Reporting: true, LastReadingAt: { } readAt }
               && state.AsOf - readAt <= BayReadingGoodFor
               && Plausible(sensor.TempF)
            ? sensor.TempF
            : null;
    }

    private static bool Plausible(double? value) => value is >= PlausibleLowF and <= PlausibleHighF;

    /// <summary>
    /// Under the threshold — and, once it has fired, still under the threshold plus the clear margin, so
    /// a reading hovering on the line does not re-arm and fire again.
    /// </summary>
    private static bool Below(
        double value,
        double threshold,
        PanelOptions options,
        IReadOnlySet<string> alreadyStanding,
        string key) =>
        value <= (alreadyStanding.Contains(key) ? threshold + options.ClearMarginF : threshold);
}
