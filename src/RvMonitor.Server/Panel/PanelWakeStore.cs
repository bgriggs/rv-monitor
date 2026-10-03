using System.Text.Json;
using Microsoft.Extensions.Options;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Panel;

/// <summary>One alarm the tablet was told about, and when. The time is what bounds how long it is honored.</summary>
public sealed record DeliveredAlarm(string Key, DateTimeOffset At);

/// <summary>
/// Keeps the delivered alarms across a restart, in a small JSON file.
///
/// Without it a deploy re-announces everything still standing, out loud. That is not hypothetical: a deploy
/// at 11:50 pm woke the tablet to say the starter battery was flat, which it has been reading for weeks.
///
/// Nothing here is allowed to matter. A missing, unreadable or unwritable file leaves the service running
/// exactly as it did before — in memory only — because an alarm that cannot be saved must still be sent.
/// </summary>
public sealed class PanelWakeStore(IOptions<PanelOptions> options, ILogger<PanelWakeStore> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The configured path, systemd's state directory, or a per-user one. It must be absolute and outside
    /// the deploy folder: a deploy moves that folder aside wholesale, so a file there would be lost on
    /// exactly the restarts this exists for. A relative setting is refused rather than quietly used.
    /// </summary>
    public string Path
    {
        get
        {
            var configured = options.Value.StateFile;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                if (System.IO.Path.IsPathRooted(configured))
                {
                    return configured;
                }

                logger.LogWarning(
                    "Panel StateFile '{Configured}' is not an absolute path; it would resolve inside the deploy "
                    + "folder and be lost on the next deploy. Falling back to the default.",
                    configured);
            }

            // StateDirectory= in the unit, which systemd creates as /var/lib/rv-monitor owned by the service
            // user and leaves alone across restarts and deploys.
            var state = Environment.GetEnvironmentVariable("STATE_DIRECTORY");
            if (!string.IsNullOrWhiteSpace(state))
            {
                return System.IO.Path.Combine(state.Split(':')[0], "panel-wake.json");
            }

            // Last resort, for a dev box or a systemd too old for StateDirectory. Rooted so that an unset
            // HOME cannot turn this into a relative path inside the deploy folder.
            var home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(
                string.IsNullOrWhiteSpace(home) ? System.IO.Path.GetTempPath() : home,
                "rv-monitor",
                "panel-wake.json"));
        }
    }

    /// <summary>
    /// The saved deliveries recent enough to honor. Pure, because this is the guard that stops the file
    /// silencing a real alarm, and it should be tested directly rather than through a hosted service.
    /// Measured in both directions, so a clock that jumped cannot pin an entry as permanently recent.
    /// </summary>
    public static IReadOnlyCollection<DeliveredAlarm> Recent(
        IEnumerable<DeliveredAlarm> saved,
        DateTimeOffset now,
        TimeSpan window) =>
        saved.Where(entry => (now - entry.At).Duration() <= window).ToArray();

    /// <summary>What the last run had delivered, or nothing at all when it cannot be read.</summary>
    public IReadOnlyCollection<DeliveredAlarm> Load()
    {
        var path = Path;
        try
        {
            if (!File.Exists(path))
            {
                // Said out loud, because "no file" and "the path is wrong" look identical from the outside,
                // and the second one brings back the midnight announcement with nothing in the journal.
                logger.LogInformation("No delivered wall panel alarms to restore from {Path}", path);
                return [];
            }

            var saved = JsonSerializer.Deserialize<DeliveredAlarm[]>(File.ReadAllText(path), Json);
            if (saved is null)
            {
                return [];
            }

            var kept = saved.Where(entry => !string.IsNullOrWhiteSpace(entry.Key)).ToArray();
            logger.LogInformation("Restored {Count} delivered wall panel alarm(s) from {Path}", kept.Length, path);
            return kept;
        }
        catch (Exception ex)
        {
            // A corrupt or unreadable file means starting fresh, which at worst re-announces once.
            logger.LogWarning(ex, "Could not read the wall panel's delivered alarms from {Path}", path);
            return [];
        }
    }

    /// <returns>Whether it was written, so the caller can try the same set again rather than assume.</returns>
    public bool Save(IReadOnlyCollection<DeliveredAlarm> delivered)
    {
        var path = Path;
        var temporary = path + ".tmp";
        try
        {
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Written beside the real file and moved over it: a rename is atomic, so a crash mid-write can
            // never leave a half-written file that would then read as "nothing was ever delivered".
            File.WriteAllText(temporary, JsonSerializer.Serialize(delivered, Json));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not save the wall panel's delivered alarms to {Path}", path);
            try
            {
                File.Delete(temporary);
            }
            catch
            {
                // Leaving one stray .tmp behind is not worth a second complaint in the log.
            }

            return false;
        }
    }
}
