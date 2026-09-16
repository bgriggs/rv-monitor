using System.Collections.Concurrent;
using System.Text.Json;

namespace RvMonitor.Server.Sources.Victron;

/// <summary>
/// Last known value of every Cerbo path we subscribe to, keyed without the <c>N/&lt;portal&gt;/</c> prefix.
/// Held separately from the MQTT client so the live source and the mock loader can both fill it and the
/// projection has one place to read. Each entry carries the time it arrived, which is how a sensor that
/// has gone quiet can be told from one that is simply steady.
/// </summary>
public sealed class VictronCache(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, VictronEntry> _values = new(StringComparer.Ordinal);

    /// <summary>The Cerbo's portal ID, learned from the first notification; every write needs it.</summary>
    public string? PortalId { get; private set; }

    public VictronValues Values => new(_values);

    public int Count => _values.Count;

    public void Set(string path, JsonElement? value) =>
        _values[path] = new VictronEntry(value, time.GetUtcNow());

    public void SetPortalId(string portalId) => PortalId = portalId;

    /// <summary>
    /// Drops everything we think we know. Called before asking for a full publish, so a device that has
    /// been removed or re-paired since cannot linger as a ghost reporting its last value forever.
    /// </summary>
    public void Clear() => _values.Clear();

    /// <summary>
    /// Splits <c>N/&lt;portal&gt;/&lt;path&gt;</c> and stores the payload's value. Returns false for topics
    /// that carry no dbus path of their own, such as the heartbeat and full_publish_completed markers —
    /// those still count as signs of life, which is the caller's business.
    /// </summary>
    public bool Accept(string topic, string payload)
    {
        var parts = topic.Split('/', 3);
        if (parts.Length < 3 || parts[0] is not "N")
        {
            return false;
        }

        PortalId ??= parts[1];

        var path = parts[2];
        if (path is "full_publish_completed" or "heartbeat")
        {
            return false;
        }

        Set(path, VictronValues.ParsePayload(payload));
        return true;
    }
}

/// <summary>One cached value and when it arrived.</summary>
public readonly record struct VictronEntry(JsonElement? Value, DateTimeOffset UpdatedAt);
