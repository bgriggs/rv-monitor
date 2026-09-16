using Microsoft.Extensions.Options;
using MQTTnet;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Sources.Controllers;

/// <summary>
/// The holding-tank heater controller. Its MQTT status deliberately leaves out the relay event log, so
/// that is polled from its HTTP endpoint — the only place the history exists.
/// </summary>
public sealed class TankHeatSource(
    IOptions<SourcesOptions> options,
    SourceStatusTracker tracker,
    IHttpClientFactory httpClientFactory,
    TimeProvider time,
    ILogger<TankHeatSource> logger) : MqttSourceBase(SourceKeys.TankHeat, tracker, logger)
{
    private readonly TankHeatOptions _options = options.Value.TankHeat;
    private TankHeatStatusDto? _status;
    private TankHeatConfigDto? _config;
    private IReadOnlyList<TankHeatEventDto> _events = [];
    private DateTimeOffset _lastEventPoll = DateTimeOffset.MinValue;

    public TankHeatStatusDto? Status => Volatile.Read(ref _status);

    public TankHeatConfigDto? Config => Volatile.Read(ref _config);

    public IReadOnlyList<TankHeatEventDto> Events => Volatile.Read(ref _events);

    public event Action<ConfigSetResultDto>? ConfigResultReceived;

    public string StatusTopic => $"{_options.TopicPrefix}/status";
    public string ConfigTopic => $"{_options.TopicPrefix}/config";
    public string ConfigSetTopic => $"{_options.TopicPrefix}/config/set";
    public string ConfigResultTopic => $"{_options.TopicPrefix}/config/set/result";
    public string AvailabilityTopic => $"{_options.TopicPrefix}/availability";

    protected override MqttClientOptions BuildOptions() =>
        new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            .WithClientId($"rv-monitor-tank-{Environment.MachineName}")
            .WithCleanSession()
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();

    protected override async Task OnConnectedAsync(IMqttClient client, CancellationToken cancellationToken)
    {
        await client.SubscribeAsync(
            new MqttClientSubscribeOptionsBuilder()
                .WithTopicFilter(StatusTopic)
                .WithTopicFilter(ConfigTopic)
                .WithTopicFilter(ConfigResultTopic)
                .WithTopicFilter(AvailabilityTopic)
                .Build(),
            cancellationToken);

        _lastEventPoll = DateTimeOffset.MinValue;
    }

    protected override Task OnMessageAsync(string topic, string payload, bool retained)
    {
        if (topic == AvailabilityTopic)
        {
            ApplyAvailability(payload);
        }
        else if (topic == StatusTopic)
        {
            if (ParsePayload<TankHeatStatusDto>(topic, payload) is { } status)
            {
                Volatile.Write(ref _status, status);
                Tracker.StatusReceived(SourceKey, status.AsOf, retained);
            }
        }
        else if (topic == ConfigTopic)
        {
            if (ParsePayload<TankHeatConfigDto>(topic, payload) is { } config)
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

    protected override async Task OnTickAsync(IMqttClient client, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now - _lastEventPoll < TimeSpan.FromSeconds(_options.EventPollSeconds))
        {
            return;
        }

        _lastEventPoll = now;
        await PollEventsAsync(cancellationToken);
    }

    private async Task PollEventsAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var http = httpClientFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(8);
            var payload = await http.GetStringAsync(_options.StatusUrl, cancellationToken);
            if (ControllerJson.Parse<TankHeatHttpStatusDto>(payload) is { RecentEvents: { } events })
            {
                Volatile.Write(ref _events, events);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The event log is a nicety: losing it must not disturb the live status coming over MQTT.
            Logger.LogDebug(ex, "tank: could not poll the relay event log from {Url}", _options.StatusUrl);
        }
    }
}
