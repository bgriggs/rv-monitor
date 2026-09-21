using System.Diagnostics;
using MQTTnet;
using MQTTnet.Exceptions;
using MQTTnet.Protocol;

namespace RvMonitor.Server.Sources;

/// <summary>
/// Shared connect/subscribe/reconnect loop for the four MQTT sources. Each one owns its own broker
/// connection: there is no central broker, and the ESP32 speaks only MQTT 3.1.1, so bridging them would
/// buy nothing. A source that cannot connect retries forever without taking the dashboard down with it.
/// </summary>
public abstract class MqttSourceBase(
    string sourceKey,
    SourceStatusTracker tracker,
    ILogger logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _publishLock = new(1, 1);
    private volatile IMqttClient? _client;

    protected string SourceKey { get; } = sourceKey;
    protected ILogger Logger { get; } = logger;
    protected SourceStatusTracker Tracker { get; } = tracker;

    /// <summary>True when the broker connection is up, which is what the command endpoints check first.</summary>
    public bool IsConnected => _client?.IsConnected ?? false;

    protected abstract MqttClientOptions BuildOptions();

    protected abstract Task OnConnectedAsync(IMqttClient client, CancellationToken cancellationToken);

    protected abstract Task OnMessageAsync(string topic, string payload, bool retained);

    /// <summary>
    /// Parses a payload, saying so when it cannot. A silent parse failure is how a source ends up
    /// looking online beside an empty card with nothing in the log to explain it.
    /// </summary>
    protected T? ParsePayload<T>(string topic, string payload) where T : class
    {
        var parsed = Controllers.ControllerJson.Parse<T>(payload);
        if (parsed is null)
        {
            Logger.LogWarning(
                "{Source}: could not parse {Topic} as {Type}; the payload shape may have changed",
                SourceKey, topic, typeof(T).Name);
        }

        return parsed;
    }

    /// <summary>
    /// Applies an availability payload. Anything other than the two known words is ignored: clearing a
    /// retained last will publishes an empty message, which must not read as "offline".
    /// </summary>
    protected void ApplyAvailability(string payload)
    {
        switch (payload.Trim())
        {
            case "online":
                Tracker.SetAvailable(SourceKey, true);
                break;
            case "offline":
                Tracker.SetAvailable(SourceKey, false);
                break;
        }
    }

    /// <summary>Runs on a timer while connected — the Victron keepalive uses it.</summary>
    protected virtual Task OnTickAsync(IMqttClient client, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    protected virtual TimeSpan TickInterval => TimeSpan.FromSeconds(5);

    /// <summary>
    /// Whether a message arriving is enough to call this source live. The Cerbo overrides it: until its
    /// full publish has landed we hold only a fraction of its values, and a half-filled dashboard must
    /// not present itself as a complete one.
    /// </summary>
    protected virtual bool CountsAsLive => true;

    /// <summary>Publishes a command. Returns false when the broker is not connected, so callers can say so.</summary>
    public async Task<bool> PublishAsync(
        string topic,
        string payload,
        MqttQualityOfServiceLevel qos = MqttQualityOfServiceLevel.AtLeastOnce,
        CancellationToken cancellationToken = default)
    {
        var client = _client;
        if (client is null || !client.IsConnected)
        {
            Logger.LogWarning("Not publishing to {Topic}: {Source} is not connected", topic, SourceKey);
            return false;
        }

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(qos)
            .Build();

        // One publish at a time: MQTTnet allows concurrent sends, but serializing keeps command ordering
        // obvious when two controls are used at once.
        await _publishLock.WaitAsync(cancellationToken);
        try
        {
            await client.PublishAsync(message, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or MqttCommunicationException)
        {
            // The reconnect loop disposes the client the moment a connection drops, which can land
            // between the check above and the send. The command simply did not go out.
            Logger.LogWarning(ex, "{Source}: publish to {Topic} failed", SourceKey, topic);
            return false;
        }
        finally
        {
            _publishLock.Release();
        }
    }

    /// <summary>
    /// Subscribes to a topic again, which makes the broker send its retained message afresh, and waits up to
    /// <paramref name="wait"/> for that copy to land. This is how a command whose reply was lost asks the
    /// device what actually happened, rather than settling for whatever happened to arrive last. It gives up
    /// quietly: the caller answers "unknown" whenever it cannot tell, so a failed re-read costs nothing.
    /// </summary>
    /// <param name="arrivals">Counts the topic's messages, which is how the wait knows the fresh copy is in.</param>
    protected async Task RereadRetainedAsync(
        string topic,
        Func<long> arrivals,
        TimeSpan wait,
        CancellationToken cancellationToken)
    {
        var client = _client;
        if (client is null || !client.IsConnected)
        {
            return;
        }

        var before = arrivals();
        try
        {
            await client.SubscribeAsync(
                new MqttClientSubscribeOptionsBuilder().WithTopicFilter(topic).Build(),
                cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Anything at all: the command has already gone out, and a throw from here would turn "we cannot
            // tell" into "failed".
            Logger.LogWarning(ex, "{Source}: could not re-read {Topic}", SourceKey, topic);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        while (arrivals() == before && Stopwatch.GetElapsedTime(started) < wait)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
    }

    public override void Dispose()
    {
        _publishLock.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var loggedFailure = false;

        while (!stoppingToken.IsCancellationRequested)
        {
            using var client = new MqttClientFactory().CreateMqttClient();
            client.ApplicationMessageReceivedAsync += async e =>
            {
                try
                {
                    if (CountsAsLive)
                    {
                        Tracker.MessageReceived(SourceKey);
                    }

                    await OnMessageAsync(
                        e.ApplicationMessage.Topic,
                        e.ApplicationMessage.ConvertPayloadToString() ?? string.Empty,
                        e.ApplicationMessage.Retain);
                }
                catch (Exception ex)
                {
                    // One malformed payload must never kill the subscription.
                    Logger.LogError(ex, "{Source}: failed to handle {Topic}", SourceKey, e.ApplicationMessage.Topic);
                }
            };

            try
            {
                await client.ConnectAsync(BuildOptions(), stoppingToken);
                _client = client;
                Tracker.SetConnected(SourceKey, true);
                await OnConnectedAsync(client, stoppingToken);
                Logger.LogInformation("{Source}: connected", SourceKey);
                loggedFailure = false;

                while (!stoppingToken.IsCancellationRequested && client.IsConnected)
                {
                    await OnTickAsync(client, stoppingToken);
                    await Task.Delay(TickInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Log the first failure of a run at warning and the rest at debug: a device that is off for
                // a week should not fill the journal.
                if (!loggedFailure)
                {
                    Logger.LogWarning(ex, "{Source}: connection failed, retrying every {Seconds}s",
                        SourceKey, RetryDelay.TotalSeconds);
                    loggedFailure = true;
                }
                else
                {
                    Logger.LogDebug(ex, "{Source}: still failing", SourceKey);
                }
            }
            finally
            {
                _client = null;
                Tracker.SetConnected(SourceKey, false);
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
