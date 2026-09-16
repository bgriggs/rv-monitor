using System.Text.Json;
using RvMonitor.Server.Sources.Victron;

namespace RvMonitor.Tests;

/// <summary>
/// Loads the real Cerbo topic capture from docs/reference so the projection is tested against the
/// system's actual output, quirks and all, rather than hand-written fixtures that always agree with us.
/// </summary>
public static class SnapshotFixture
{
    private static readonly Lazy<VictronCache> Loaded = new(Load);

    public static VictronCache Cache => Loaded.Value;

    public static VictronValues Values => Loaded.Value.Values;

    private static VictronCache Load()
    {
        var path = FindRepoFile(Path.Combine("docs", "reference", "cerbo-topics-2026-09-13.json"));
        var cache = new VictronCache(TimeProvider.System);
        using var document = JsonDocument.Parse(File.ReadAllText(path));

        if (document.RootElement.TryGetProperty("portalId", out var portal) && portal.GetString() is { } id)
        {
            cache.SetPortalId(id);
        }

        foreach (var topic in document.RootElement.GetProperty("topics").EnumerateObject())
        {
            var parts = topic.Name.Split('/', 3);
            if (parts.Length == 3 && parts[0] == "N")
            {
                cache.Set(parts[2], topic.Value.ValueKind == JsonValueKind.Null ? null : topic.Value.Clone());
            }
        }

        return cache;
    }

    private static string FindRepoFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find {relative} above {AppContext.BaseDirectory}");
    }
}
