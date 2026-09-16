using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Formatter;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Sources.Controllers;

/// <summary>
/// The ESP32 that refills the diesel heater's Aux Tank. It is its own broker, speaks only MQTT 3.1.1, and
/// publishes at 1 Hz with no retain, no last will and no timestamps — so everything about when things
/// happened is derived in <see cref="FuelPumpTracker"/> from the transitions we see.
/// </summary>
public sealed class FuelPumpSource(
    IOptions<SourcesOptions> options,
    SourceStatusTracker tracker,
    TimeProvider time,
    ILogger<FuelPumpSource> logger) : MqttSourceBase(SourceKeys.FuelPump, tracker, logger)
{
    private readonly FuelPumpOptions _options = options.Value.FuelPump;
    private readonly FuelPumpTracker _pump = new(time);

    /// <summary>One consistent view: status and derived figures cannot come from different messages.</summary>
    public FuelPumpReading? Reading => _pump.Snapshot();

    public string StatusTopic => $"{_options.TopicPrefix}/status";
    public string CommandTopic => $"{_options.TopicPrefix}/command";

    protected override MqttClientOptions BuildOptions() =>
        new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            // PicoMQTT drops an MQTT 5 connect as a protocol violation, and caps client IDs at 64 chars.
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithClientId($"rv-monitor-pump-{Environment.MachineName}")
            .WithCleanSession()
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();

    protected override async Task OnConnectedAsync(IMqttClient client, CancellationToken cancellationToken) =>
        await client.SubscribeAsync(StatusTopic, cancellationToken: cancellationToken);

    protected override Task OnMessageAsync(string topic, string payload, bool retained)
    {
        if (topic == StatusTopic && ParsePayload<FuelPumpStatusDto>(topic, payload) is { } status)
        {
            _pump.Update(status);
        }

        return Task.CompletedTask;
    }
}
