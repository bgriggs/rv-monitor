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
    ];

    private readonly VictronOptions _options = options.Value.Victron;
    private DateTimeOffset _lastKeepAlive = DateTimeOffset.MinValue;
    private bool _fullPublishRequested;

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
        var builder = new MqttClientSubscribeOptionsBuilder();
        foreach (var filter in TopicFilters)
        {
            builder.WithTopicFilter(filter);
        }

        await client.SubscribeAsync(builder.Build(), cancellationToken);

        // Start from nothing: a device removed or re-paired while we were away would otherwise linger in
        // the cache forever, reporting its last value as though it were live.
        Cache.Clear();

        // A reconnect needs a fresh full publish, since we will have missed changes while away.
        _fullPublishRequested = false;
        _lastKeepAlive = DateTimeOffset.MinValue;
    }

    protected override Task OnMessageAsync(string topic, string payload, bool retained)
    {
        Cache.Accept(topic, payload);
        return Task.CompletedTask;
    }

    protected override async Task OnTickAsync(IMqttClient client, CancellationToken cancellationToken)
    {
        if (Cache.PortalId is not { } portal)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (!_fullPublishRequested)
        {
            // Empty payload: send me everything you have.
            await PublishAsync($"R/{portal}/keepalive", string.Empty,
                MqttQualityOfServiceLevel.AtMostOnce, cancellationToken);
            _fullPublishRequested = true;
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
