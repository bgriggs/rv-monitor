using System.Text.Json;
using Microsoft.Extensions.Options;
using MQTTnet;
using RvMonitor.Server.Model;
using RvMonitor.Server.Options;
using RvMonitor.Server.Sources.Controllers;

namespace RvMonitor.Server.Sources.DieselHeater;

/// <summary>
/// The diesel heater manager, which shares this host. Status and settings arrive on separate retained
/// topics and a client needs both: the status carries no settings at all. Events are not retained, so the
/// recent-activity list starts empty after a restart and fills as things happen.
/// </summary>
public sealed class DieselHeaterSource(
    IOptions<SourcesOptions> options,
    SourceStatusTracker tracker,
    TimeProvider time,
    ILogger<DieselHeaterSource> logger) : MqttSourceBase(SourceKeys.DieselHeater, tracker, logger)
{
    private const int EventBufferSize = 50;

    private readonly MqttEndpointOptions _options = options.Value.DieselHeater;
    private readonly Lock _eventGate = new();
    private readonly LinkedList<HeaterEvent> _events = new();

    private HeaterStatusDto? _status;
    private HeaterConfigDto? _config;
    private long _statusArrivals;

    public HeaterStatusDto? Status => Volatile.Read(ref _status);

    public HeaterConfigDto? Config => Volatile.Read(ref _config);

    public IReadOnlyList<HeaterEvent> Events
    {
        get
        {
            lock (_eventGate)
            {
                return [.. _events];
            }
        }
    }

    public event Action<HeaterConfigResultDto>? ConfigResultReceived;

    public event Action<HeaterCommandResultDto>? CommandResultReceived;

    public string StatusTopic => $"{_options.TopicPrefix}/status";
    public string ConfigTopic => $"{_options.TopicPrefix}/config";
    public string ConfigSetTopic => $"{_options.TopicPrefix}/config/set";
    public string ConfigResultTopic => $"{_options.TopicPrefix}/config/set/result";
    public string CommandTopic => $"{_options.TopicPrefix}/command";
    public string CommandResultTopic => $"{_options.TopicPrefix}/command/result";
    public string EventsTopic => $"{_options.TopicPrefix}/events";
    public string AvailabilityTopic => $"{_options.TopicPrefix}/availability";

    /// <summary>
    /// Has the broker send the retained status again and returns it once it lands, or after
    /// <paramref name="wait"/> with whatever is held. Both reply topics go out at QoS 0, so this is what a
    /// lost reply falls back on.
    /// </summary>
    public async Task<HeaterStatusDto?> RereadStatusAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        await RereadRetainedAsync(StatusTopic, () => Interlocked.Read(ref _statusArrivals), wait, cancellationToken);
        return Status;
    }

    protected override MqttClientOptions BuildOptions() =>
        new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            // Must not collide with diesel-heater-<machine>, diesel-heater-cerbo-<machine> or
            // diesel-heater-pump-<machine>: a collision knocks the service off a broker it heats with.
            .WithClientId($"rv-monitor-heater-{Environment.MachineName}")
            .WithCleanSession()
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();

    protected override async Task OnConnectedAsync(IMqttClient client, CancellationToken cancellationToken) =>
        await client.SubscribeAsync(
            new MqttClientSubscribeOptionsBuilder()
                .WithTopicFilter(StatusTopic)
                .WithTopicFilter(ConfigTopic)
                .WithTopicFilter(ConfigResultTopic)
                .WithTopicFilter(CommandResultTopic)
                .WithTopicFilter(EventsTopic)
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
            if (ParsePayload<HeaterStatusDto>(topic, payload) is { } status)
            {
                Volatile.Write(ref _status, status);
                Interlocked.Increment(ref _statusArrivals);
                Tracker.StatusReceived(SourceKey, status.AsOf, retained);
            }
        }
        else if (topic == ConfigTopic)
        {
            if (ParsePayload<HeaterConfigDto>(topic, payload) is { } config)
            {
                Volatile.Write(ref _config, config);
            }
        }
        else if (topic == EventsTopic)
        {
            AddEvent(payload);
        }
        else if (topic == ConfigResultTopic)
        {
            if (ParsePayload<HeaterConfigResultDto>(topic, payload) is { } result)
            {
                ConfigResultReceived?.Invoke(result);
            }
        }
        else if (topic == CommandResultTopic)
        {
            if (ParsePayload<HeaterCommandResultDto>(topic, payload) is { } result)
            {
                CommandResultReceived?.Invoke(result);
            }
        }

        return Task.CompletedTask;
    }

    private void AddEvent(string payload)
    {
        JsonElement raw;
        try
        {
            // Cloned so the element outlives the document, which is disposed here to return its buffer.
            using var document = JsonDocument.Parse(payload);
            raw = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            Logger.LogWarning("{Source}: could not parse an event payload", SourceKey);
            return;
        }

        // Anything on the LAN can publish to this broker, so nothing here may assume a shape.
        if (raw.ValueKind != JsonValueKind.Object
            || !raw.TryGetProperty("type", out var type)
            || type.ValueKind != JsonValueKind.String
            || type.GetString() is not { } typeName)
        {
            return;
        }

        var at = raw.TryGetProperty("at", out var atValue)
                 && atValue.ValueKind == JsonValueKind.String
                 && atValue.TryGetDateTimeOffset(out var parsed)
            ? parsed
            : time.GetUtcNow();

        var entry = HeaterEventSentences.ToEvent(new HeaterEventDto(at, typeName, raw));
        lock (_eventGate)
        {
            _events.AddFirst(entry);
            while (_events.Count > EventBufferSize)
            {
                _events.RemoveLast();
            }
        }
    }
}
