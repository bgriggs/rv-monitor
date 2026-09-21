using System.Text.Json.Nodes;
using RvMonitor.Server.Sources.Controllers;
using RvMonitor.Server.Sources.DieselHeater;

namespace RvMonitor.Server.Commands;

/// <summary>A tank heater override as asked for: "on" or "off" for so many minutes, or "auto" to end one.</summary>
public sealed record TankOverrideRequest(string Mode, int? Minutes)
{
    /// <summary>Reads a request <see cref="Api.Validation.TankOverride"/> has already passed.</summary>
    public static TankOverrideRequest From(JsonObject body)
    {
        var mode = body["mode"]!.GetValue<string>();
        return new TankOverrideRequest(mode, mode == "auto" ? null : (int)body["minutes"]!.GetValue<double>());
    }
}

/// <summary>A <c>setHeater</c> as asked for: on at a Heat Level, or off, for so many minutes.</summary>
public sealed record SetHeaterRequest(bool On, int? HeatLevel, int Minutes)
{
    /// <summary>Reads arguments validation has already passed, or null if they are not a setHeater's.</summary>
    public static SetHeaterRequest? From(JsonObject? arguments)
    {
        if (arguments?["on"] is not JsonValue on || !on.TryGetValue<bool>(out var isOn)
            || arguments["minutes"] is not JsonValue minutes || !minutes.TryGetValue<double>(out var mins))
        {
            return null;
        }

        int? level = isOn && arguments["heatLevel"] is JsonValue heat && heat.TryGetValue<double>(out var value)
            ? (int)value
            : null;
        return new SetHeaterRequest(isOn, level, (int)mins);
    }

    /// <summary>
    /// The arguments as the manager is sent them: whole numbers, and <c>heatLevel</c> explicitly null for a
    /// heater held off, the way the manager spells it in its own status.
    /// </summary>
    public JsonObject ToJson() => new()
    {
        ["on"] = On,
        ["heatLevel"] = On ? HeatLevel : null,
        ["minutes"] = Minutes,
    };
}

/// <summary>
/// What to tell someone about the two user controls: the tank heater override and User Control of the
/// heater. Kept apart from the MQTT plumbing so the rules can be tested without a broker.
///
/// The rule that matters is what a lost reply means. Both replies go out at QoS 0, so silence is not a
/// refusal. The retained status is the other witness, and it can prove a change landed — but it can never
/// prove one did not, because the device may not have republished yet. So without a reply the answer is
/// "applied" or "unknown", never "failed": telling someone "not applied" while the heaters are in fact
/// being held off is how they end up pressing the button twice.
/// </summary>
public static class ControlOutcome
{
    public const string SetHeater = "setHeater";
    public const string ReleaseUserControl = "releaseUserControl";

    public static CommandResult TankOverride(TankOverrideRequest request, TankOverrideResultDto reply) =>
        reply.Success
            ? CommandResult.Applied(TankOverrideApplied(request))
            : CommandResult.RefusedBy(reply.Errors, "The tank heater controller refused the override.");

    /// <param name="before">The override in force before the request went out.</param>
    /// <param name="after">The status as re-read from the broker once the reply failed to come.</param>
    public static CommandResult TankOverrideWithoutReply(
        TankOverrideRequest request,
        TankHeatOverrideDto? before,
        TankHeatStatusDto? after)
    {
        var landed = after is not null && (request.Mode == "auto"
            ? after.Override is null
            // The same override as before, times and all, could just be the request not having landed yet.
            : after.Override is { } now && Is(now.Mode, request.Mode) && !SameOverride(before, now));

        return landed
            ? CommandResult.Applied(TankOverrideApplied(request))
            : CommandResult.Unconfirmed(
                "The tank heater controller did not answer, and its status does not show the change yet. Its "
                + "reply can be lost, so check the tank heaters before trying again.");
    }

    public static bool IsUserControl(string command) => command is SetHeater or ReleaseUserControl;

    /// <summary>What a successful heater command says. The older commands keep their plain "Done".</summary>
    public static string HeaterApplied(string command, JsonObject? arguments) => command switch
    {
        SetHeater when SetHeaterRequest.From(arguments) is { } request => request.On
            ? request.HeatLevel is { } level
                ? $"Heater on at Heat Level {level} for {Duration(request.Minutes)}"
                : $"Heater on for {Duration(request.Minutes)}"
            : $"Heater held off for {Duration(request.Minutes)}",
        ReleaseUserControl => "User Control ended — normal control resumes",
        _ => "Done",
    };

    /// <param name="before">The User Control in force before the command went out.</param>
    /// <param name="after">The status as re-read from the broker once the reply failed to come.</param>
    public static CommandResult UserControlWithoutReply(
        string command,
        JsonObject? arguments,
        HeaterUserControlDto? before,
        HeaterStatusDto? after)
    {
        var landed = after is not null && command switch
        {
            ReleaseUserControl => after.UserControl is null,
            SetHeater => SetHeaterRequest.From(arguments) is { } request
                         && after.UserControl is { } now
                         && now.On == request.On
                         && (!request.On || now.HeatLevel == request.HeatLevel)
                         && !SameUserControl(before, now),
            _ => false,
        };

        return landed
            ? CommandResult.Applied(HeaterApplied(command, arguments))
            : CommandResult.Unconfirmed(
                "The heater manager did not answer within 35 seconds, and its status does not show the change "
                + "yet. Its reply can be lost, so check the heater before trying again.");
    }

    private static string TankOverrideApplied(TankOverrideRequest request) => request.Mode switch
    {
        "on" => $"Tank heaters held on for {Duration(request.Minutes ?? 0)}",
        "off" => $"Tank heaters held off for {Duration(request.Minutes ?? 0)}",
        _ => "Tank heaters back on their thresholds",
    };

    /// <summary>"4 hours", "1 hour", "90 minutes" — the words the panel's presets use.</summary>
    private static string Duration(int minutes) => minutes % 60 == 0
        ? minutes == 60 ? "1 hour" : $"{minutes / 60} hours"
        : $"{minutes} minutes";

    private static bool Is(string? mode, string wanted) => string.Equals(mode, wanted, StringComparison.OrdinalIgnoreCase);

    private static bool SameOverride(TankHeatOverrideDto? before, TankHeatOverrideDto now) =>
        before is not null
        && Is(before.Mode, now.Mode ?? "")
        && before.StartedAt == now.StartedAt
        && before.EndsAt == now.EndsAt;

    private static bool SameUserControl(HeaterUserControlDto? before, HeaterUserControlDto now) =>
        before is not null
        && before.On == now.On
        && before.HeatLevel == now.HeatLevel
        && before.StartedAt == now.StartedAt
        && before.EndsAt == now.EndsAt;
}
