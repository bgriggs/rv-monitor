using Microsoft.Extensions.Options;
using MQTTnet;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Sources.Controllers;

/// <summary>
/// The water-line circulation controller on its own Raspberry Pi. Status, settings and availability are
/// all retained, so everything is known within a moment of connecting.
/// </summary>
public sealed class CirculateSource(
    IOptions<SourcesOptions> options,
    SourceStatusTracker tracker,
    ILogger<CirculateSource> logger) : MqttSourceBase(SourceKeys.Circulate, tracker, logger)
{
    private readonly MqttEndpointOptions _options = options.Value.Circulate;
    private CirculateStatusDto? _status;
    private CirculateConfigDto? _config;

    public CirculateStatusDto? Status => Volatile.Read(ref _status);

    public CirculateConfigDto? Config => Volatile.Read(ref _config);

    /// <summary>Raised for every settings reply, so a pending command can be resolved.</summary>
    public event Action<ConfigSetResultDto>? ConfigResultReceived;

    public string StatusTopic => $"{_options.TopicPrefix}/status";
    public string ConfigTopic => $"{_options.TopicPrefix}/config";
    public string ConfigSetTopic => $"{_options.TopicPrefix}/config/set";
    public string ConfigResultTopic => $"{_options.TopicPrefix}/config/set/result";
    public string AvailabilityTopic => $"{_options.TopicPrefix}/availability";

    protected override MqttClientOptions BuildOptions() =>
        new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            // The controller itself connects as circulate-water-<machine>; a collision would knock it off
            // its own broker, and it is what keeps the water lines from freezing.
            .WithClientId($"rv-monitor-circulate-{Environment.MachineName}")
            .WithCleanSession()
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();

    protected override async Task OnConnectedAsync(IMqttClient client, CancellationToken cancellationToken) =>
        await client.SubscribeAsync(
            new MqttClientSubscribeOptionsBuilder()
                .WithTopicFilter(StatusTopic)
                .WithTopicFilter(ConfigTopic)
                .WithTopicFilter(ConfigResultTopic)
                .WithTopicFilter(AvailabilityTopic)
                .Build(),
            cancellationToken);

    protected override Task OnMessageAsync(string topic, string payload, bool retained)
    {
        if (topic == AvailabilityTopic)
        {
            ApplyAvailability(payload);
        }
        else if (topic == StatusTopic)
        {
            if (ParsePayload<CirculateStatusDto>(topic, payload) is { } status)
            {
                Volatile.Write(ref _status, status);
                // A retained status can be hours old on connect, so it is judged by its own timestamp.
                Tracker.StatusReceived(SourceKey, status.AsOf, retained);
            }
        }
        else if (topic == ConfigTopic)
        {
            if (ParsePayload<CirculateConfigDto>(topic, payload) is { } config)
            {
                Volatile.Write(ref _config, config);
            }
        }
        else if (topic == ConfigResultTopic)
        {
            if (ParsePayload<ConfigSetResultDto>(topic, payload) is { } result)
            {
                ConfigResultReceived?.Invoke(result);
            }
        }

        return Task.CompletedTask;
    }
}
