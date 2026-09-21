using System.Text.Json;
using System.Text.Json.Nodes;
using RvMonitor.Server.Commands;

namespace RvMonitor.Server.Api;

public sealed record GeneratorStartRequest(int? DurationMinutes);

public sealed record HeaterCommandRequest(string Command, JsonObject? Arguments);

/// <summary>
/// The control surface. Every endpoint answers only once the device has confirmed the change, or once
/// waiting for it has run out — the browser shows pending until then, which is the design's flow.
/// </summary>
public static class CommandEndpoints
{
    public static void MapCommands(this WebApplication app)
    {
        var api = app.MapGroup("/api").AddEndpointFilter<SameSiteOnlyFilter>();

        api.MapPost("/generator/start", async (
            GeneratorStartRequest? request,
            CommandService commands,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (request?.DurationMinutes is { } minutes && (minutes < 1 || minutes > 720))
            {
                return Fail("A timed run must be between 1 and 720 minutes.");
            }

            return Respond(await commands.StartGeneratorAsync(request?.DurationMinutes, Client(http), ct));
        });

        api.MapPost("/generator/stop", async (CommandService commands, HttpContext http, CancellationToken ct) =>
            Respond(await commands.StopGeneratorAsync(Client(http), ct)));

        api.MapPost("/fuel-pump/{action}", async (
            string action,
            CommandService commands,
            HttpContext http,
            CancellationToken ct) =>
        {
            var command = action.ToUpperInvariant();
            if (command is not ("ON" or "OFF" or "AUTO"))
            {
                return Fail("Unknown pump command.");
            }

            return Respond(await commands.FuelPumpAsync(command, Client(http), ct));
        });

        api.MapPost("/circulate/config", async (
            JsonObject edit,
            CommandService commands,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (Validation.Circulate(edit) is { } error)
            {
                return Fail(error);
            }

            return Respond(await commands.CirculateConfigAsync(edit, Client(http), ct));
        });

        api.MapPost("/tank-heat/config", async (
            JsonObject edit,
            CommandService commands,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (Validation.TankHeat(edit) is { } error)
            {
                return Fail(error);
            }

            return Respond(await commands.TankHeatConfigAsync(edit, Client(http), ct));
        });

        api.MapPost("/tank-heat/override", async (
            JsonObject body,
            CommandService commands,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (Validation.TankOverride(body) is { } error)
            {
                return Fail(error);
            }

            return Respond(await commands.TankOverrideAsync(TankOverrideRequest.From(body), Client(http), ct));
        });

        api.MapPost("/diesel-heater/config", async (
            JsonObject edit,
            CommandService commands,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (Validation.Heater(edit) is { } error)
            {
                return Fail(error);
            }

            return Respond(await commands.HeaterConfigAsync(edit, Client(http), ct));
        });

        api.MapPost("/diesel-heater/command", async (
            HeaterCommandRequest request,
            CommandService commands,
            HttpContext http,
            CancellationToken ct) =>
        {
            string[] allowed =
            [
                "releaseOverride", "clearFaultLockout", "endHold", "setAway", "recordFuelMeasurement",
                "resetFuelConsumed", ControlOutcome.SetHeater, ControlOutcome.ReleaseUserControl,
            ];

            if (!allowed.Contains(request.Command))
            {
                return Fail("Unknown heater command.");
            }

            if (Validation.HeaterCommandArguments(request) is { } error)
            {
                return Fail(error);
            }

            return Respond(await commands.HeaterCommandAsync(request.Command, request.Arguments, Client(http), ct));
        });

        api.MapGet("/audit", (CommandAuditLog audit) => audit.Recent());
    }

    private static IResult Respond(CommandResult result) =>
        Results.Json(new { ok = result.Ok, unknown = result.Unknown, message = result.Message });

    private static IResult Fail(string message) => Results.BadRequest(new { ok = false, unknown = false, message });

    /// <summary>There is no login on the RV's network, so the address is as much identity as there is.</summary>
    private static string Client(HttpContext http) =>
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

/// <summary>
/// Refuses commands a browser was talked into sending from another site. There is no login to steal, but
/// a page open on the same laptop should not be able to start the generator through a hidden form post.
/// </summary>
public sealed class SameSiteOnlyFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsPost(request.Method))
        {
            return await next(context);
        }

        // Browsers that send it: anything but same-origin/none is someone else's page. Browsers that do
        // not send it (and curl) are unaffected, which keeps the API usable from a script on the LAN.
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (!string.IsNullOrEmpty(site) && site is not ("same-origin" or "none"))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}

/// <summary>
/// Range checks that mirror each device's own. The device is still the authority — these exist so an edit
/// that could never be accepted is not published at all, since for the tank controller every published
/// edit restarts its control loop and briefly switches the heaters off.
/// </summary>
public static class Validation
{
    public static string? Circulate(JsonObject edit)
    {
        if (edit.Count == 0)
        {
            return "The edit was empty.";
        }

        foreach (var (key, value) in edit)
        {
            if (key is not ("Stage1" or "Stage2"))
            {
                return $"Unknown setting '{key}'.";
            }

            if (value is not JsonObject stage)
            {
                return $"'{key}' must be an object.";
            }

            foreach (var (field, setting) in stage)
            {
                var error = field switch
                {
                    "TempThresholdF" => WholeNumber(setting, -60, 120, $"{key}.{field}"),
                    "CirculateFrequencyMins" => WholeNumber(setting, 1, 1440, $"{key}.{field}"),
                    "CirculateDurationSecs" => WholeNumber(setting, 1, 600, $"{key}.{field}"),
                    _ => $"Unknown setting '{key}.{field}'.",
                };

                if (error is not null)
                {
                    return error;
                }
            }
        }

        return null;
    }

    public static string? TankHeat(JsonObject edit)
    {
        if (edit.Count == 0)
        {
            return "The edit was empty.";
        }

        foreach (var (key, value) in edit)
        {
            if (key is not ("TempThresholdDegF" or "TempThresholdOffDegF"))
            {
                return $"Unknown setting '{key}'.";
            }

            if (Number(value, -40, 120, key) is { } error)
            {
                return error;
            }
        }

        if (edit["TempThresholdDegF"]?.GetValue<double>() is { } on
            && edit["TempThresholdOffDegF"]?.GetValue<double>() is { } off
            && off <= on)
        {
            return "The off threshold must be above the on threshold.";
        }

        return null;
    }

    public static string? Heater(JsonObject edit)
    {
        if (edit.Count == 0)
        {
            return "The edit was empty.";
        }

        foreach (var (key, value) in edit)
        {
            var error = key switch
            {
                "enabled" => value is JsonValue flag && flag.TryGetValue<bool>(out _) ? null : "'enabled' must be true or false.",
                "minimumTemperatureF" => Number(value, 35, 70, key),
                "hysteresisF" => Number(value, 1, 10, key),
                "faultRetries" => WholeNumber(value, 0, 3, key),
                "holdLimitMins" => WholeNumber(value, 15, 720, key),
                "warmUpMarginMins" => WholeNumber(value, 0, 120, key),
                "wakeTarget" => WakeTarget(value),
                _ => $"Unknown setting '{key}'.",
            };

            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    public static string? HeaterCommandArguments(HeaterCommandRequest request) => request.Command switch
    {
        "setAway" => request.Arguments?["away"] is JsonValue away && away.TryGetValue<bool>(out _)
            ? null
            : "'away' must be true or false.",
        // The Aux Tank is 23.5 cm deep inside (24.1 cm outside, 3 mm walls), so a depth beyond that cannot be a
        // measurement of it. The heater manager refuses the same bound.
        "recordFuelMeasurement" => Number(request.Arguments?["fuelDepthCm"], 0.1, 23.5, "fuelDepthCm"),
        ControlOutcome.SetHeater => SetHeater(request.Arguments),
        _ => null,
    };

    /// <summary>
    /// A tank heater override: "on" or "off" for 1 to 720 minutes, or "auto" to end one. The controller
    /// ignores minutes for "auto", so they are not checked for it either — "back to normal" must never fail
    /// over a field it does not use.
    /// </summary>
    public static string? TankOverride(JsonObject body)
    {
        foreach (var (key, _) in body)
        {
            if (key is not ("mode" or "minutes"))
            {
                return $"Unknown field '{key}'.";
            }
        }

        if (body["mode"] is not JsonValue modeValue
            || !modeValue.TryGetValue<string>(out var mode)
            || mode is not ("on" or "off" or "auto"))
        {
            return "'mode' must be on, off or auto.";
        }

        return mode == "auto" ? null : WholeNumber(body["minutes"], 1, 720, "minutes");
    }

    /// <summary>
    /// Mirrors the manager's bounds: HeatModel.LowestHeatLevel and HighestHeatLevel are 1 and 4, and every
    /// User Control ends, within 12 hours. The Heat Level only matters when the heater is to be on.
    /// </summary>
    private static string? SetHeater(JsonObject? arguments)
    {
        if (arguments?["on"] is not JsonValue onValue || !onValue.TryGetValue<bool>(out var on))
        {
            return "'on' must be true or false.";
        }

        if (on && WholeNumber(arguments["heatLevel"], 1, 4, "heatLevel") is { } levelError)
        {
            return levelError;
        }

        return WholeNumber(arguments["minutes"], 1, 720, "minutes");
    }

    private static string? WakeTarget(JsonNode? value)
    {
        if (value is not JsonObject target)
        {
            return "'wakeTarget' must be an object.";
        }

        foreach (var (field, setting) in target)
        {
            var error = field switch
            {
                "time" => setting?.GetValue<string>() is { } text
                          && System.Text.RegularExpressions.Regex.IsMatch(text, @"^([01]\d|2[0-3]):[0-5]\d$")
                    ? null
                    : "The Wake Target time must be a 24-hour Mountain time like 07:30.",
                // The floor moves with Minimum Temperature + Hysteresis; the manager has the final say.
                "temperatureF" => Number(setting, 35, 80, "wakeTarget.temperatureF"),
                _ => $"Unknown setting 'wakeTarget.{field}'.",
            };

            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    private static string? Number(JsonNode? value, double low, double high, string name)
    {
        if (value is not JsonValue node || !node.TryGetValue<double>(out var number))
        {
            return $"'{name}' must be a number.";
        }

        return number < low || number > high ? $"'{name}' must be between {low} and {high}." : null;
    }

    private static string? WholeNumber(JsonNode? value, int low, int high, string name)
    {
        if (value is not JsonValue node || !node.TryGetValue<double>(out var number) || number % 1 != 0)
        {
            return $"'{name}' must be a whole number.";
        }

        return number < low || number > high ? $"'{name}' must be between {low} and {high}." : null;
    }
}
