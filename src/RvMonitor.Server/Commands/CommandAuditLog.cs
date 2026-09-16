using System.Collections.Concurrent;

namespace RvMonitor.Server.Commands;

public sealed record CommandAuditEntry(
    DateTimeOffset At,
    string Command,
    string? Detail,
    string Client,
    bool Ok,
    string Outcome);

/// <summary>
/// Every command and what came of it. There is no login on the RV's network, so this is the only record
/// of who asked the generator to start — kept in memory and in the log, which is enough for a dashboard
/// whose whole audience is the two people in the vehicle.
/// </summary>
public sealed class CommandAuditLog(TimeProvider time, ILogger<CommandAuditLog> logger)
{
    private const int Capacity = 200;
    private readonly ConcurrentQueue<CommandAuditEntry> _entries = new();

    public void Record(string command, string? detail, string client, CommandResult result)
    {
        var entry = new CommandAuditEntry(
            time.GetUtcNow(),
            command,
            detail,
            client,
            result.Ok,
            result.Unknown ? "unknown" : result.Ok ? "applied" : "rejected");

        _entries.Enqueue(entry);
        while (_entries.Count > Capacity && _entries.TryDequeue(out _))
        {
            // Keep only the recent ones.
        }

        logger.LogInformation(
            "Command {Command} ({Detail}) from {Client}: {Outcome} — {Message}",
            command, detail ?? "-", client, entry.Outcome, result.Message);
    }

    public IReadOnlyList<CommandAuditEntry> Recent() => [.. _entries.Reverse()];
}
