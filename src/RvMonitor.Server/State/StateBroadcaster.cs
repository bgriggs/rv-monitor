using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using RvMonitor.Server.Model;

namespace RvMonitor.Server.State;

/// <summary>
/// Composes the state twice a second and pushes it to connected browsers when it has actually changed.
/// The comparison is over the serialized payload: <see cref="RvState"/> holds dictionaries and lists that
/// are rebuilt on every compose, so record equality would report "different" every time and turn this
/// into an unconditional 2 Hz broadcast over the RV's Wi-Fi.
/// </summary>
public sealed class StateBroadcaster(
    StateComposer composer,
    IHubContext<StateHub> hub,
    ILogger<StateBroadcaster> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
    private static readonly JsonSerializerOptions ComparisonJson = new(JsonSerializerDefaults.Web);

    private byte[]? _lastPayload;

    /// <summary>The last composed state, handed to browsers as they connect.</summary>
    public RvState? Current { get; private set; }

    public RvState Snapshot() => Current ?? composer.Compose();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var next = composer.Compose();
                Current = next;

                var payload = JsonSerializer.SerializeToUtf8Bytes(Normalize(next), ComparisonJson);
                if (_lastPayload is null || !payload.AsSpan().SequenceEqual(_lastPayload))
                {
                    _lastPayload = payload;
                    await hub.Clients.All.SendAsync("state", next, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to compose or broadcast the state");
            }

            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Drops the two things that always differ: the compose time, and the sub-second part of each
    /// source's last-message time. The UI shows those ages to the second, so finer changes are noise.
    /// </summary>
    private static RvState Normalize(RvState state) => state with
    {
        AsOf = default,
        Sources = state.Sources.ToDictionary(
            pair => pair.Key,
            pair => pair.Value with
            {
                LastMessageAt = pair.Value.LastMessageAt is { } at
                    ? new DateTimeOffset(at.Ticks - (at.Ticks % TimeSpan.TicksPerSecond), at.Offset)
                    : null,
            }),
    };
}
