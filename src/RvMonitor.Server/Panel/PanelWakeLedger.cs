namespace RvMonitor.Server.Panel;

/// <summary>
/// Remembers what the tablet has been told, and decides what to send it on this tick.
///
/// Three states, and the distinction between them is the whole job. An alarm can be <em>standing</em> (the
/// condition is true), <em>delivered</em> (the tablet took it), or waiting on a <em>retry</em> (it is
/// standing, the tablet did not take it, and we are backing off before trying again). Collapsing delivered
/// into standing is what would let an alarm announced to an unreachable tablet count as announced.
/// </summary>
public sealed class PanelWakeLedger(TimeProvider time)
{
    /// <summary>
    /// How long to wait after each failed attempt. The last entry repeats, so a tablet that is switched
    /// off or not yet bought costs one attempt every quarter hour rather than one every five seconds.
    /// </summary>
    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
    ];

    private readonly HashSet<string> _standing = [];
    private readonly HashSet<string> _delivered = [];
    private readonly Dictionary<string, (int Attempts, DateTimeOffset NextAt)> _retries = [];

    /// <summary>
    /// What is standing, which is what widens the clear threshold on the next evaluation.
    /// </summary>
    public IReadOnlySet<string> Standing => _standing;

    /// <summary>Whether this is the first attempt at an alarm, so the log says so only once.</summary>
    public bool IsFirstAttempt(PanelAlarm alarm) => !_retries.ContainsKey(alarm.Key);

    /// <summary>
    /// Takes this tick's standing alarms and returns the ones to send now: the new ones, and the ones
    /// whose backoff has expired.
    /// </summary>
    /// <param name="knowable">
    /// The conditions that can be judged right now. Anything outside this set is unknown rather than
    /// clear — a controller that missed two publishes is stale, not recovered, and forgetting an alarm
    /// on that basis would re-arm it and announce the same freeze again on the next reading.
    /// </param>
    public IReadOnlyList<PanelAlarm> DueNow(IReadOnlyList<PanelAlarm> standing, IReadOnlySet<string> knowable)
    {
        var keys = standing.Select(alarm => alarm.Key).ToHashSet();

        foreach (var key in _standing.Where(key => knowable.Contains(key) && !keys.Contains(key)).ToList())
        {
            _standing.Remove(key);
            _delivered.Remove(key);
            _retries.Remove(key);
        }

        var now = time.GetUtcNow();
        var due = new List<PanelAlarm>();

        foreach (var alarm in standing)
        {
            _standing.Add(alarm.Key);

            if (_delivered.Contains(alarm.Key))
            {
                continue;
            }

            if (_retries.TryGetValue(alarm.Key, out var retry) && now < retry.NextAt)
            {
                continue;
            }

            due.Add(alarm);
        }

        return due;
    }

    public void Delivered(PanelAlarm alarm)
    {
        _delivered.Add(alarm.Key);
        _retries.Remove(alarm.Key);
    }

    /// <returns>How long until the next attempt, for the log.</returns>
    public TimeSpan Failed(PanelAlarm alarm)
    {
        var attempts = (_retries.TryGetValue(alarm.Key, out var retry) ? retry.Attempts : 0) + 1;
        var wait = Backoff[Math.Min(attempts - 1, Backoff.Length - 1)];
        _retries[alarm.Key] = (attempts, time.GetUtcNow() + wait);
        return wait;
    }
}
