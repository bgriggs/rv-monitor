using System.Globalization;
using System.Text.Json;

namespace RvMonitor.Server.Sources.Victron;

/// <summary>
/// The Cerbo's published values, keyed by dbus path with the <c>N/&lt;portal&gt;/</c> prefix stripped —
/// for example <c>system/0/Dc/Battery/Soc</c>. Payloads are <c>{"value": x}</c>, where a null value means
/// "not present", which is why every accessor returns a nullable.
/// </summary>
public sealed class VictronValues(IReadOnlyDictionary<string, VictronEntry> values)
{
    public IReadOnlyDictionary<string, VictronEntry> Raw => values;

    public static JsonElement? ParsePayload(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("value", out var value))
            {
                return null;
            }

            return value.ValueKind == JsonValueKind.Null ? null : value.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public double? Number(string path)
    {
        if (!values.TryGetValue(path, out var entry) || entry.Value is not { } element)
        {
            return null;
        }

        return element.ValueKind switch
        {
            JsonValueKind.Number => element.GetDouble(),
            JsonValueKind.String when double.TryParse(
                element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
    }

    /// <summary>
    /// Whole-number accessor. Counters such as the generator's accumulated runtime are already in the
    /// millions, so the value is clamped rather than allowed to wrap into a negative.
    /// </summary>
    public int? Int(string path) => Number(path) is { } value
        ? (int)Math.Clamp(Math.Round(value), int.MinValue, int.MaxValue)
        : null;

    public bool Flag(string path) => Int(path) is 1;

    public string? Text(string path)
    {
        if (!values.TryGetValue(path, out var entry) || entry.Value is not { } element)
        {
            return null;
        }

        return element.ValueKind == JsonValueKind.String ? element.GetString() : element.ToString();
    }

    /// <summary>Celsius to Fahrenheit: dbus is always Celsius however the Cerbo's own display is set.</summary>
    public double? Fahrenheit(string path) => Number(path) is { } celsius ? celsius * 1.8 + 32 : null;

    /// <summary>When this path last arrived, which is what tells a quiet sensor from a steady one.</summary>
    public DateTimeOffset? UpdatedAt(string path) =>
        values.TryGetValue(path, out var entry) ? entry.UpdatedAt : null;

    /// <summary>
    /// Device instances present for a service, e.g. "temperature" → [20, 21, 28…], in numeric order so a
    /// three-digit instance cannot sort ahead of a two-digit one.
    /// </summary>
    public IReadOnlyList<string> Instances(string service)
    {
        var prefix = service + "/";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in values.Keys)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var rest = key.AsSpan(prefix.Length);
            var slash = rest.IndexOf('/');
            if (slash > 0)
            {
                seen.Add(rest[..slash].ToString());
            }
        }

        return [.. seen.OrderBy(NumericKey).ThenBy(i => i, StringComparer.Ordinal)];
    }

    public string? FirstInstance(string service) => Instances(service).FirstOrDefault();

    private static long NumericKey(string instance) =>
        long.TryParse(instance, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : long.MaxValue;
}
