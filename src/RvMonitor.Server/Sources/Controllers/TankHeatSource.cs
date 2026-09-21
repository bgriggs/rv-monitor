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
    private long _statusArrivals;

    public TankHeatStatusDto? Status => Volatile.Read(ref _status);

    public TankHeatConfigDto? Config => Volatile.Read(ref _config);

    public IReadOnlyList<TankHeatEventDto> Events => Volatile.Read(ref _events);

    public event Action<ConfigSetResultDto>? ConfigResultReceived;

    public event Action<TankOverrideResultDto>? OverrideResultReceived;

    public string StatusTopic => $"{_options.TopicPrefix}/status";
    public string ConfigTopic => $"{_options.TopicPrefix}/config";
    public string ConfigSetTopic => $"{_options.TopicPrefix}/config/set";
    public string ConfigResultTopic => $"{_options.TopicPrefix}/config/set/result";
    public string OverrideSetTopic => $"{_options.TopicPrefix}/override/set";
    public string OverrideResultTopic => $"{_options.TopicPrefix}/override/set/result";
    public string AvailabilityTopic => $"{_options.TopicPrefix}/availability";

    /// <summary>
    /// Has the broker send the retained status again and returns it once it lands, or after
    /// <paramref name="wait"/> with whatever is held. The override reply goes out at QoS 0, so this is
    /// what a lost one falls back on.
    /// </summary>
    public async Task<TankHeatStatusDto?> RereadStatusAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        await RereadRetainedAsync(StatusTopic, () => Interlocked.Read(ref _statusArrivals), wait, cancellationToken);
        return Status;
    }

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
                .WithTopicFilter(OverrideResultTopic)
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
                Interlocked.Increment(ref _statusArrivals);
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
        else if (topic == OverrideResultTopic)
        {
            if (ParsePayload<TankOverrideResultDto>(topic, payload) is { } result)
            {
                // The reply carries the override now in force. The contract promises a status only for relay
                // changes, and an override that leaves the relay where it was may not publish one, so the
                // reply is adopted rather than leaving the card on the old override for up to a minute. The
                // next status replaces it either way. Anyone's reply counts: it is the controller's own word.
                if (result.Success && Status is { } status)
                {
                    Volatile.Write(ref _status, status with { Override = result.Override });
                }

                OverrideResultReceived?.Invoke(result);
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
            // Only the event log is taken from here. The endpoint also carries the override, but up to a minute
            // late: the override comes from the MQTT status alone, which a slow poll must never overwrite.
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
