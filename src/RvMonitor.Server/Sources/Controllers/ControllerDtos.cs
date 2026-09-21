using System.Text.Json;

namespace RvMonitor.Server.Sources.Controllers;

/// <summary>
/// The payloads the three custom controllers publish, exactly as they publish them. The circulation and
/// tank-heater controllers use camelCase for status and PascalCase for settings, so everything is
/// deserialized case-insensitively.
/// </summary>
public static class ControllerJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public static T? Parse<T>(string payload) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, Options);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }
}

public sealed record CirculateStatusDto(
    DateTimeOffset? AsOf,
    DateTimeOffset? StartedAt,
    double? CurrentTemperatureF,
    DateTimeOffset? TemperatureReadAt,
    int? ActiveStage,
    bool SolenoidIsOpen,
    DateTimeOffset? LastCirculationAt,
    int? LastCirculationDurationSecs,
    string? LastError,
    DateTimeOffset? LastErrorAt);

public sealed record CirculateStageDto(
    int TempThresholdF,
    int CirculateFrequencyMins,
    int CirculateDurationSecs);

public sealed record CirculateConfigDto(
    CirculateStageDto? Stage1,
    CirculateStageDto? Stage2,
    string? CerboIP,
    int? SensorVRMInstance,
    int? TempCheckFrequencySecs);

/// <param name="TemperatureSource">
/// "tanks", "outside" (the fallback sensor) or null (neither is reading). Kept raw because its absence and its
/// null mean opposite things: a controller from before the fallback leaves the key out and is reading the Tanks
/// sensor as it always has, while an explicit null is one with no reading from either sensor, holding the heat on.
/// </param>
/// <param name="TemperatureReadAt">When the reading in force was taken, or null with none.</param>
public sealed record TankHeatStatusDto(
    DateTimeOffset? AsOf,
    double? CurrentTemperatureF,
    bool RelayIsOn,
    DateTimeOffset? RelayChangedAt,
    double MonthlyOnHours,
    double MonthlyOnPercent,
    TankHeatOverrideDto? Override,
    JsonElement TemperatureSource,
    DateTimeOffset? TemperatureReadAt);

/// <summary>
/// A tank heater override in force: the relay held <c>on</c> or <c>off</c> until <c>endsAt</c>, whatever the
/// thresholds say. Null in the status while the controller is following its thresholds.
/// </summary>
public sealed record TankHeatOverrideDto(string? Mode, DateTimeOffset? StartedAt, DateTimeOffset? EndsAt);

public sealed record TankHeatConfigDto(double? TempThresholdDegF, double? TempThresholdOffDegF);

public sealed record TankHeatEventDto(DateTimeOffset Timestamp, bool IsOn, double? TemperatureF);

/// <summary>The controller's HTTP endpoint, which unlike its MQTT status carries the relay event log.</summary>
public sealed record TankHeatHttpStatusDto(
    double? CurrentTemperatureF,
    bool RelayIsOn,
    IReadOnlyList<TankHeatEventDto>? RecentEvents,
    double MonthlyOnHours,
    double MonthlyOnPercent,
    DateTimeOffset? AsOf);

public sealed record FuelPumpStatusDto(
    double FuelLevel,
    double Voltage,
    bool PumpOn,
    string State,
    bool Manual,
    bool Failsafe);

/// <summary>Reply to a settings edit. The tank and circulation controllers carry no request id.</summary>
public sealed record ConfigSetResultDto(
    string? RequestId,
    bool Success,
    IReadOnlyList<string>? Errors,
    JsonElement? Config);

/// <summary>
/// Reply to an override request. Unlike the settings reply this one echoes the request's id, so a reply
/// meant for another client of the broker is never taken as ours.
/// </summary>
public sealed record TankOverrideResultDto(
    string? RequestId,
    bool Success,
    IReadOnlyList<string>? Errors,
    TankHeatOverrideDto? Override);
