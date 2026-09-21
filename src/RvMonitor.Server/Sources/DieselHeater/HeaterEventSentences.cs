using System.Text.Json;
using RvMonitor.Server.Model;

namespace RvMonitor.Server.Sources.DieselHeater;

/// <summary>
/// Turns the manager's events into the plain sentences the design's recent-activity list shows. The
/// vocabulary is fixed by the design ("Warm-up", "Hold", "Manual Override", "User Control", "Heat Level"),
/// and state names stay plain rather than becoming codes.
/// </summary>
public static class HeaterEventSentences
{
    public static HeaterEvent ToEvent(HeaterEventDto dto)
    {
        var (sentence, tone) = Describe(dto);
        // The manager stamps every event with the Cabin Temperature as it stood; it leaves the field out rather than
        // guess when no sensor could give one.
        return new HeaterEvent(dto.At, dto.Type, sentence, tone, Number(dto.Raw, "cabinTemperatureF"));
    }

    private static (string Sentence, string Tone) Describe(HeaterEventDto dto)
    {
        var raw = dto.Raw;
        return dto.Type switch
        {
            "heaterCommanded" => Bool(raw, "on")
                ? (Int(raw, "heatLevel") is { } level
                    ? $"Heater commanded on at Heat Level {level}"
                    : "Heater commanded on", "ink2")
                : ("Heater commanded off", "ink2"),

            "manualOverrideStarted" => ($"Manual Override started · {OverrideChange(Text(raw, "change"))}", "warn"),
            "manualOverrideEnded" => Text(raw, "reason") is "midnight"
                ? ("Manual Override ended at midnight", "ok")
                : ("Manual Override released", "ok"),

            // Holding the heater off is the one that takes heat away, so it is the one that reads as a warning.
            "userControlStarted" => Bool(raw, "on")
                ? ($"User Control started · {(Int(raw, "heatLevel") is { } userLevel
                    ? $"on at Heat Level {userLevel}"
                    : "heater on")}{Lasting(dto.At, raw)}", "ok")
                : ($"User Control started · heater held off{Lasting(dto.At, raw)}", "warn"),
            // Ending by itself or by request is normal control resuming. The others cut it short, and the
            // reason is the part worth reading: two are the manager taking the heater back for safety — the
            // Cabin down at its floor, or the Aux Tank that cannot be refilled. With no Cabin reading nothing
            // takes the heater back: the Cabin falls back to the heater's own panel whenever the heater answers,
            // so this means the heater is unreachable, and nothing changes until it answers again.
            "userControlEnded" => Text(raw, "reason") switch
            {
                "user" => ("User Control released", "ok"),
                "expired" => ("User Control ended at its end time", "ok"),
                "minimumTemperature" => ("User Control ended — the Cabin fell to the Minimum Temperature", "warn"),
                "rationing" => ("User Control ended — Rationing started, so the manager took the heater back", "warn"),
                "cabinUnavailable" =>
                    ("User Control ended — no sensor could read the Cabin; normal control resumes once it can be read",
                        "warn"),
                "manualOverride" => ("User Control ended — the heater was worked by hand", "warn"),
                "faultLockout" => ("User Control ended by a Fault Lockout", "warn"),
                _ => ("User Control ended", "ink2"),
            },

            // The manager omits the key when the heater reported no code, so saying "fault code 0" would
            // be inventing one.
            "heaterFault" => (Int(raw, "faultCode") is { } code and not HeaterProjection.NoFaultCode
                ? $"Heater Fault · fault code {code}"
                : "Heater Fault · the heater stopped itself", "alarm"),
            "faultRetry" => (Int(raw, "retry") is { } retry ? $"Fault Retry {retry}" : "Fault Retry", "warn"),
            "faultLockout" => ("Fault Lockout — the heater stopped itself and will not restart", "alarm"),
            "faultLockoutCleared" => ("Fault Lockout cleared", "ok"),

            "rationingStarted" => ("Rationing started — the Aux Tank cannot be refilled", "warn"),
            "rationingEnded" => ("Rationing ended", "ok"),

            "warmUpStarted" => ("Warm-up started", "ok"),
            "warmUpReached" => (Bool(raw, "onTime")
                ? "Reached the Wake Target on time"
                : "Reached the Wake Target late", Bool(raw, "onTime") ? "ok" : "warn"),
            "warmUpEnded" => ($"Warm-up ended ({EndReason(Text(raw, "reason"))})", "ink2"),

            "holdStarted" => ("Hold started", "ok"),
            "holdEnded" => ($"Hold ended ({EndReason(Text(raw, "reason"))})", "ink2"),

            "awayChanged" => (Bool(raw, "away") ? "Away turned on" : "Away turned off", "ink2"),
            "heaterUnreachable" => ("Heater unreachable — showing its last reading", "warn"),
            "heaterReachable" => ("Heater reachable again", "ok"),
            "cabinSourceChanged" => ($"Cabin source changed to the {CabinSource(Text(raw, "source"))}", "warn"),

            "fuelMeasurementRecorded" => (Number(raw, "fuelDepthCm") is { } depth
                ? $"Fuel measurement recorded · {depth:0.0} cm"
                : "Fuel measurement recorded", "ink2"),
            "fuelConsumedReset" => ("Fuel Consumed reset", "ink2"),

            "settingsChanged" => ("Settings changed", "ink2"),
            "enabledChanged" => (Bool(raw, "enabled")
                ? "Heater manager enabled"
                : "Heater manager disabled — nothing is protecting the Cabin", Bool(raw, "enabled") ? "ok" : "warn"),

            // An unknown event is still worth showing: better a plain type than a silent gap.
            _ => (Humanize(dto.Type), "ink2"),
        };
    }

    /// <summary>" for 2 h", from the event's own time to its <c>endsAt</c>; empty when it has none worth reading.</summary>
    private static string Lasting(DateTimeOffset at, JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object
            || !raw.TryGetProperty("endsAt", out var value)
            || value.ValueKind != JsonValueKind.String
            || !value.TryGetDateTimeOffset(out var endsAt))
        {
            return "";
        }

        // Both times normally come from the manager's clock, so the difference holds even when that clock is off.
        // An event with no "at" of its own is stamped with ours on arrival, which is near enough for a duration.
        var minutes = (int)Math.Round((endsAt - at).TotalMinutes);
        if (minutes <= 0 || minutes > 24 * 60)
        {
            return "";
        }

        return minutes < 60
            ? $" for {minutes} min"
            : minutes % 60 == 0
                ? $" for {minutes / 60} h"
                : $" for {minutes / 60} h {minutes % 60} m";
    }

    private static string OverrideChange(string? change) => change switch
    {
        "switchedOn" => "switched on by hand",
        "switchedOff" => "switched off by hand",
        "heatLevel" => "Heat Level changed by hand",
        "mode" => "mode changed by hand",
        _ => "the heater was worked by hand",
    };

    private static string EndReason(string? reason) => reason switch
    {
        "user" => "ended by you",
        "limit" => "Hold Limit reached",
        "away" => "Away",
        "rationing" => "Rationing",
        "wakeTargetChanged" => "Wake Target changed",
        "clockUnsynchronized" => "clock not synchronized",
        _ => reason ?? "no reason given",
    };

    private static string CabinSource(string? source) => source switch
    {
        "ruuvi" => "Ruuvi sensor",
        "panel" => "Panel sensor",
        "unavailable" => "no available sensor",
        _ => source ?? "another sensor",
    };

    /// <summary>"warmUpStarted" → "Warm up started", so a new event type still reads as a sentence.</summary>
    private static string Humanize(string type)
    {
        var text = string.Concat(type.Select(c => char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
        return text.Length == 0 ? type : char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static bool Bool(JsonElement raw, string name) =>
        raw.ValueKind == JsonValueKind.Object
        && raw.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.True;

    private static int? Int(JsonElement raw, string name) =>
        raw.ValueKind == JsonValueKind.Object
        && raw.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        // TryGetInt32 rather than GetInt32: a value published as 4.0 would throw.
        && value.TryGetInt32(out var parsed)
            ? parsed
            : null;

    private static double? Number(JsonElement raw, string name) =>
        raw.ValueKind == JsonValueKind.Object
        && raw.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        // Anything on the LAN can publish here, and every event is read for a temperature now rather than one.
        // A number too big for a double parses as an infinity, which our own state could not then be written as.
        && value.TryGetDouble(out var parsed)
        && double.IsFinite(parsed)
            ? parsed
            : null;

    private static string? Text(JsonElement raw, string name) =>
        raw.ValueKind == JsonValueKind.Object
        && raw.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
