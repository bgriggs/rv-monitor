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

public sealed record TankHeatStatusDto(
    DateTimeOffset? AsOf,
    double? CurrentTemperatureF,
    bool RelayIsOn,
    DateTimeOffset? RelayChangedAt,
    double MonthlyOnHours,
    double MonthlyOnPercent);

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
