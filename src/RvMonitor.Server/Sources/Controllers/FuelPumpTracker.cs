namespace RvMonitor.Server.Sources.Controllers;

/// <summary>One consistent view of the pump, so a status arriving mid-read cannot mix two of them.</summary>
public sealed record FuelPumpReading(
    FuelPumpStatusDto Status,
    double SmoothedLevel,
    DateTimeOffset? StateSince,
    int? PumpOnSeconds);

/// <summary>
/// Everything the ESP32 does not tell us, derived from what we watch arrive: a smoothed level, how long
/// the current state has held, and how long the pump has been running. It publishes no timestamps and
/// nothing retained, so none of this survives a gap — and pretending otherwise is what would let a
/// manual run overshoot into the fail-safe that needs a physical power cycle.
/// </summary>
public sealed class FuelPumpTracker(TimeProvider time)
{
    /// <summary>Roughly ten seconds of 1 Hz samples: enough to settle the float sender's ±0.5 % noise.</summary>
    private const int SmoothingWindow = 10;

    /// <summary>Longer than this without a status and the derived figures no longer mean anything.</summary>
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(15);

    private readonly Lock _gate = new();
    private readonly Queue<double> _levels = new();

    private FuelPumpStatusDto? _status;
    private DateTimeOffset? _lastSeen;
    private string? _lastState;
    private DateTimeOffset? _stateSince;
    private DateTimeOffset? _pumpOnSince;
    private bool _runStartSeen;

    public void Update(FuelPumpStatusDto status)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            var firstSight = _status is null;
            if (_lastSeen is { } last && now - last > Gap)
            {
                // Coming back after a gap is a fresh start: averaging the new level with pre-outage
                // samples would show the old level for ten seconds.
                Reset();
                firstSight = true;
            }

            _lastSeen = now;
            _status = status;

            _levels.Enqueue(status.FuelLevel);
            while (_levels.Count > SmoothingWindow)
            {
                _levels.Dequeue();
            }

            if (_lastState is null || !string.Equals(_lastState, status.State, StringComparison.Ordinal))
            {
                _lastState = status.State;
                _stateSince = now;
            }

            if (status.PumpOn)
            {
                if (_pumpOnSince is null)
                {
                    _pumpOnSince = now;
                    // If it was already running the first time we saw it, we have no idea when it
                    // started — and a limit armed from here could fire past the fail-safe latch.
                    _runStartSeen = !firstSight;
                }
            }
            else
            {
                _pumpOnSince = null;
                _runStartSeen = false;
            }
        }
    }

    public FuelPumpReading? Snapshot()
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_status is not { } status)
            {
                return null;
            }

            var quiet = _lastSeen is not { } last || now - last > Gap;
            return new FuelPumpReading(
                status,
                _levels.Count > 0 ? _levels.Average() : status.FuelLevel,
                _stateSince,
                // Once it has gone quiet the run time would just be wall-clock arithmetic about a pump we
                // cannot hear.
                !quiet && _runStartSeen && _pumpOnSince is { } since
                    ? (int)(now - since).TotalSeconds
                    : null);
        }
    }

    private void Reset()
    {
        _levels.Clear();
        _status = null;
        _lastState = null;
        _stateSince = null;
        _pumpOnSince = null;
        _runStartSeen = false;
    }
}
