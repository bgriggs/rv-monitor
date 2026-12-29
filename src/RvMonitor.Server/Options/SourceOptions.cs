namespace RvMonitor.Server.Options;

/// <summary>Where every source lives. Defaults are the RV's real addresses; appsettings can override them.</summary>
public sealed class SourcesOptions
{
    public const string Section = "Sources";

    public VictronOptions Victron { get; set; } = new();
    public MqttEndpointOptions Circulate { get; set; } = new() { Host = "192.168.10.50", TopicPrefix = "rv/circulate" };
    public TankHeatOptions TankHeat { get; set; } = new();
    public FuelPumpOptions FuelPump { get; set; } = new();
    public MqttEndpointOptions DieselHeater { get; set; } = new() { Host = "127.0.0.1", TopicPrefix = "rv/diesel-heater" };
    public EnergyMonitorOptions EnergyMonitor { get; set; } = new();

    /// <summary>Replays the captured Cerbo snapshot instead of connecting, so the UI can be built off-LAN.</summary>
    public bool Mock { get; set; }

    public string MockTopicsPath { get; set; } = "docs/reference/cerbo-topics-2026-09-13.json";
}

/// <summary>The Emporia energy monitor, which offers nothing on the LAN but an answer to a ping.</summary>
public sealed class EnergyMonitorOptions
{
    public string Host { get; set; } = "192.168.13.79";

    /// <summary>Seconds between pings. How long silence takes to count as offline is the tracker's business.</summary>
    public int PingSeconds { get; set; } = 15;

    public int TimeoutSeconds { get; set; } = 3;
}

public class MqttEndpointOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 1883;
    public string TopicPrefix { get; set; } = "";
}

public sealed class VictronOptions : MqttEndpointOptions
{
    public VictronOptions()
    {
        Host = "192.168.10.100";
    }

    /// <summary>Seconds between keepalives. The Cerbo stops publishing after 60 s of silence.</summary>
    public int KeepAliveSeconds { get; set; } = 30;
}

public sealed class TankHeatOptions : MqttEndpointOptions
{
    public TankHeatOptions()
    {
        Host = "192.168.10.241";
        TopicPrefix = "rv/tank-controller";
    }

    /// <summary>The relay event history is only on the controller's HTTP endpoint, not its MQTT status.</summary>
    public string StatusUrl { get; set; } = "http://192.168.10.241/api/status";

    public int EventPollSeconds { get; set; } = 60;

    /// <summary>
    /// The Cerbo sensor instance the controller follows. It is not published anywhere, so it is mirrored
    /// here purely to name the sensor in the UI — which is what would reveal a controller pointed at the
    /// wrong tag after a re-pair.
    /// </summary>
    public int? SensorInstance { get; set; } = 33;
}

public sealed class FuelPumpOptions : MqttEndpointOptions
{
    public FuelPumpOptions()
    {
        Host = "192.168.10.240";
        TopicPrefix = "heater-controller";
    }

    /// <summary>
    /// How long a manual pump run may last before the dashboard turns it off. The controller latches a
    /// fail-safe at 240 s that only a physical power cycle clears, so this stays well short of it.
    /// </summary>
    public int ManualRunLimitSecs { get; set; } = 150;
}
