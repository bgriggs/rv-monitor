using System.Text.Json;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Protocol;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Sources.Victron;

/// <summary>
/// Reads the Cerbo GX over its dbus-flashmq bridge. The Cerbo stops publishing 60 s after the last
/// keepalive, so one goes out every 30: the first with an empty payload to trigger a full publish, the
/// rest asking it to suppress the republish so we only get changes.
/// </summary>
public sealed class VictronSource(
    IOptions<SourcesOptions> options,
    VictronCache cache,
    SourceStatusTracker tracker,
    TimeProvider time,
    ILogger<VictronSource> logger) : MqttSourceBase(SourceKeys.Victron, tracker, logger)
{
    private static readonly string[] TopicFilters =
    [
        // Deliberately narrow: the full tree is ~3,500 topics, most of them settings and per-day history.
        "N/+/system/0/#",
        "N/+/battery/+/#",
        "N/+/solarcharger/+/#",
        "N/+/vebus/+/#",
        "N/+/temperature/+/#",
        "N/+/generator/0/#",
        "N/+/digitalinput/+/#",
        "N/+/ble/0/Devices/#",
        // Auto-start thresholds live in settings, not on the generator service.
        "N/+/settings/0/Settings/Generator0/#",
        // A beat of its own. After the first keepalive the Cerbo sends only changes, so without this a
        // perfectly healthy but steady system would age into "stale" and train us to ignore the badge.
        "N/+/heartbeat",
        // Marks the end of a full publish: before it lands we hold only part of the tree.
        "N/+/full_publish_completed",
    ];

    /// <summary>
    /// If the Cerbo never sends its end-of-publish marker, stop waiting and show what we have rather than
    /// reporting stale forever.
    /// </summary>
    private static readonly TimeSpan FullPublishGrace = TimeSpan.FromSeconds(20);

    private readonly VictronOptions _options = options.Value.Victron;
    private DateTimeOffset _lastKeepAlive = DateTimeOffset.MinValue;
    private long _connectedAtTicks = long.MaxValue;
    private int _fullPublishRequested;
    private volatile bool _fullPublishCompleted;

    /// <summary>
    /// The cache is cleared on connect, so it is only complete once the full publish lands. Read from the
    /// MQTT receive threads, so the connect time is written and read atomically.
    /// </summary>
    protected override bool CountsAsLive =>
        _fullPublishCompleted
        || time.GetUtcNow() - new DateTimeOffset(Interlocked.Read(ref _connectedAtTicks), TimeSpan.Zero) > FullPublishGrace;

    /// <summary>Checked once a second so the first keepalive goes out as soon as the portal ID is known.</summary>
    protected override TimeSpan TickInterval => TimeSpan.FromSeconds(1);

    public VictronCache Cache { get; } = cache;

    /// <summary>
    /// Writes a value back to the Cerbo, e.g. <c>generator/0/ManualStart</c>. Returns false when the
    /// portal ID is not known yet or the broker is down, which the command endpoints report as a failure
    /// rather than pretending the command landed.
    /// </summary>
    public async Task<bool> WriteAsync(string path, object value, CancellationToken cancellationToken = default)
    {
        if (Cache.PortalId is not { } portal)
        {
            Logger.LogWarning("Cannot write {Path}: the Cerbo portal ID is not known yet", path);
            return false;
        }

        var payload = JsonSerializer.Serialize(new { value });
        return await PublishAsync($"W/{portal}/{path}", payload, cancellationToken: cancellationToken);
    }

    protected override MqttClientOptions BuildOptions() =>
        new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            // Must differ from the diesel-heater service's own Cerbo client ID, or one of us gets dropped.
            .WithClientId($"rv-monitor-victron-{Environment.MachineName}")
            .WithCleanSession()
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();

    protected override async Task OnConnectedAsync(IMqttClient client, CancellationToken cancellationToken)
    {
        // Everything is reset before subscribing. The other way round, retained messages start arriving
        // against the previous connection's state: they would count as live, and then be wiped by the
        // clear — a moment where the dashboard says "online" over an empty cache.
        Cache.Clear();
        Interlocked.Exchange(ref _fullPublishRequested, 0);
        _fullPublishCompleted = false;
        Interlocked.Exchange(ref _connectedAtTicks, time.GetUtcNow().UtcTicks);
        _lastKeepAlive = DateTimeOffset.MinValue;

        var builder = new MqttClientSubscribeOptionsBuilder();
        foreach (var filter in TopicFilters)
        {
            builder.WithTopicFilter(filter);
        }

        await client.SubscribeAsync(builder.Build(), cancellationToken);
    }

    protected override async Task OnMessageAsync(string topic, string payload, bool retained)
    {
        Cache.Accept(topic, payload);

        if (topic.EndsWith("/full_publish_completed", StringComparison.Ordinal))
        {
            _fullPublishCompleted = true;
            Tracker.MessageReceived(SourceKey);
            return;
        }

        // The portal ID can only be learned from an inbound topic, so the first keepalive goes out the
        // moment one arrives rather than waiting for the next tick. Without it the dashboard would spend
        // its first seconds showing a fraction of the tree.
        if (Cache.PortalId is { } portal && Interlocked.Exchange(ref _fullPublishRequested, 1) == 0)
        {
            _lastKeepAlive = time.GetUtcNow();
            await PublishAsync($"R/{portal}/keepalive", string.Empty, MqttQualityOfServiceLevel.AtMostOnce);
        }
    }

    protected override async Task OnTickAsync(IMqttClient client, CancellationToken cancellationToken)
    {
        if (Cache.PortalId is not { } portal)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (Interlocked.Exchange(ref _fullPublishRequested, 1) == 0)
        {
            // Empty payload: send me everything you have. Normally the first inbound message has already
            // done this; this covers the case where the Cerbo says nothing until asked.
            await PublishAsync($"R/{portal}/keepalive", string.Empty,
                MqttQualityOfServiceLevel.AtMostOnce, cancellationToken);
            _lastKeepAlive = now;
            return;
        }

        if (now - _lastKeepAlive < TimeSpan.FromSeconds(_options.KeepAliveSeconds))
        {
            return;
        }

        await PublishAsync(
            $"R/{portal}/keepalive",
            """{"keepalive-options":["suppress-republish"]}""",
            MqttQualityOfServiceLevel.AtMostOnce,
            cancellationToken);
        _lastKeepAlive = now;
    }
}
