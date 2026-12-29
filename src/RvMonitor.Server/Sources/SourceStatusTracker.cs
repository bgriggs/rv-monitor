using System.Collections.Concurrent;
using RvMonitor.Server.Model;

namespace RvMonitor.Server.Sources;

/// <summary>
/// Tracks how fresh each source is. A source is offline when we have no connection to it, or when it
/// published an availability of "offline"; stale when the connection is up but its data has aged past
/// its own window. The windows differ because the devices report at very different rates: the fuel pump
/// every second, the freeze-protection controllers every 60.
/// </summary>
public sealed class SourceStatusTracker(TimeProvider time)
{
    private sealed record Entry(
        DateTimeOffset? LastMessageAt,
        DateTimeOffset? LastDataAt,
        DateTimeOffset? ConnectedAt,
        bool Connected,
        bool? Available);

    /// <param name="Stale">How old the newest reading may be before it stops counting as live.</param>
    /// <param name="Offline">When silence alone means gone, rather than merely stale.</param>
    /// <param name="ExpectsTimestamps">
    /// True for the three services that stamp their status with an <c>asOf</c>. For those, an
    /// availability topic alone is not evidence of life — the retained "online" outlives the publisher.
    /// </param>
    private sealed record Window(TimeSpan Stale, TimeSpan? Offline, bool ExpectsTimestamps);

    private static readonly IReadOnlyDictionary<string, Window> Windows = new Dictionary<string, Window>
    {
        [SourceKeys.Victron] = new(TimeSpan.FromSeconds(30), null, ExpectsTimestamps: false),
        [SourceKeys.Circulate] = new(TimeSpan.FromSeconds(150), null, ExpectsTimestamps: true),
        [SourceKeys.TankHeat] = new(TimeSpan.FromSeconds(150), null, ExpectsTimestamps: true),
        // The pump publishes at 1 Hz but can stall about 10 s while a client hogs it, so 15 s is stale
        // rather than offline; a full minute of silence means it is gone.
        [SourceKeys.FuelPump] = new(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60), ExpectsTimestamps: false),
        [SourceKeys.DieselHeater] = new(TimeSpan.FromSeconds(150), null, ExpectsTimestamps: true),
        // Only ever pinged, so there is no reading to go stale: it is either answering or gone. Three minutes
        // is a dozen pings, which a busy Wi-Fi does not lose in a row.
        [SourceKeys.EnergyMonitor] = new(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(3), ExpectsTimestamps: false),
    };

    private static readonly Window DefaultWindow = new(TimeSpan.FromSeconds(150), null, ExpectsTimestamps: false);

    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    public void MessageReceived(string key)
    {
        var now = time.GetUtcNow();
        _entries.AddOrUpdate(
            key,
            _ => new Entry(now, null, now, true, null),
            (_, e) => e with { LastMessageAt = now, Connected = true, ConnectedAt = e.ConnectedAt ?? now });
    }

    /// <summary>
    /// Records a status payload.
    /// <para>
    /// A message we watched arrive is proof of life whatever its own clock says — the Pis have no
    /// real-time clock and can come up hours behind after a power cut, and refusing to trust them would
    /// disable the controls of a controller that is working perfectly.
    /// </para>
    /// <para>
    /// A <paramref name="retained"/> message is different: the broker replays it on subscribe however
    /// old it is, so a controller that died an hour ago would look live until its last will registered.
    /// Those are judged by their own timestamp.
    /// </para>
    /// </summary>
    public void StatusReceived(string key, DateTimeOffset? reportedAt, bool retained)
    {
        var now = time.GetUtcNow();
        if (!retained || reportedAt is null)
        {
            MessageReceived(key);
            if (!retained)
            {
                // Seen arriving: this is as fresh as it gets.
                _entries.AddOrUpdate(
                    key,
                    _ => new Entry(now, now, now, true, null),
                    (_, e) => e with { LastDataAt = now });
            }

            return;
        }

        // A retained message from a clock running fast must not hold itself "online" indefinitely.
        var stamp = reportedAt.Value;
        var clamped = stamp > now ? now : stamp;
        _entries.AddOrUpdate(
            key,
            _ => new Entry(now, clamped, now, true, null),
            (_, e) => e with
            {
                LastMessageAt = now,
                LastDataAt = e.LastDataAt is { } previous && previous > clamped ? previous : clamped,
                Connected = true,
                ConnectedAt = e.ConnectedAt ?? now,
            });
    }

    public void SetConnected(string key, bool connected)
    {
        var now = time.GetUtcNow();
        _entries.AddOrUpdate(
            key,
            _ => new Entry(null, null, connected ? now : null, connected, null),
            (_, e) => e with
            {
                Connected = connected,
                // Stamped on the transition into connected, so a reconnect cannot inherit the freshness
                // of data received before the outage.
                ConnectedAt = connected ? (e.Connected ? e.ConnectedAt ?? now : now) : null,
            });
    }

    /// <summary>Records a retained availability topic: the controllers publish "offline" as their last will.</summary>
    public void SetAvailable(string key, bool available)
    {
        var now = time.GetUtcNow();
        _entries.AddOrUpdate(
            key,
            _ => new Entry(null, null, now, true, available),
            (_, e) => e with { Available = available });
    }

    public DateTimeOffset? LastMessageAt(string key) =>
        _entries.TryGetValue(key, out var entry) ? entry.LastDataAt ?? entry.LastMessageAt : null;

    public IReadOnlyDictionary<string, SourceHealth> Snapshot()
    {
        var now = time.GetUtcNow();
        var result = new Dictionary<string, SourceHealth>(SourceKeys.All.Count);
        foreach (var (key, name, detail) in SourceKeys.All)
        {
            _entries.TryGetValue(key, out var entry);
            var reported = entry?.LastDataAt ?? entry?.LastMessageAt;
            result[key] = new SourceHealth(key, name, detail, Status(key, entry, now), reported);
        }

        return result;
    }

    private static string Status(string key, Entry? entry, DateTimeOffset now)
    {
        if (entry is null || !entry.Connected || entry.Available == false)
        {
            return SourceHealth.Offline;
        }

        var window = Windows.GetValueOrDefault(key, DefaultWindow);

        if ((entry.LastDataAt ?? entry.LastMessageAt) is not { } last)
        {
            // Connected, but it has not said anything yet: its values are not live, so never call it online.
            return SourceHealth.Stale;
        }

        // Nothing has arrived since this connection came up: the broker is there, the publisher may not
        // be. Only applied to sources whose freshness is measured by arrival — the timestamped ones
        // already age out on their own asOf, and would otherwise flash stale after every reconnect while
        // their retained status is still perfectly current.
        if (!window.ExpectsTimestamps && entry.ConnectedAt is { } connectedAt && last < connectedAt)
        {
            return SourceHealth.Stale;
        }

        // Availability alone, with no timestamped status behind it, is not proof of life.
        if (window.ExpectsTimestamps && entry.LastDataAt is null)
        {
            return SourceHealth.Stale;
        }

        var age = now - last;
        if (window.Offline is { } offlineAfter && age > offlineAfter)
        {
            return SourceHealth.Offline;
        }

        return age > window.Stale ? SourceHealth.Stale : SourceHealth.Online;
    }
}
