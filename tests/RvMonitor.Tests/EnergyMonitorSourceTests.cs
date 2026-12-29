using System.Net.NetworkInformation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using RvMonitor.Server.Model;
using RvMonitor.Server.Options;
using RvMonitor.Server.Sources;
using RvMonitor.Server.Sources.EnergyMonitor;

namespace RvMonitor.Tests;

/// <summary>
/// The energy monitor can only be pinged, so what matters is that a real outage shows within minutes while
/// the odd lost ping over Wi-Fi shows nothing at all.
/// </summary>
public class EnergyMonitorSourceTests
{
    private sealed class FakePing(SourceStatusTracker tracker, TimeProvider time) : EnergyMonitorSource(
        tracker,
        Microsoft.Extensions.Options.Options.Create(new SourcesOptions()),
        time,
        NullLogger<EnergyMonitorSource>.Instance)
    {
        public Func<bool> Answer { get; set; } = () => true;

        protected override Task<bool> PingAsync(CancellationToken cancellationToken) => Task.FromResult(Answer());
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 21, 0, 0, TimeSpan.Zero));
    private readonly SourceStatusTracker _tracker;
    private readonly FakePing _source;

    public EnergyMonitorSourceTests()
    {
        _tracker = new SourceStatusTracker(_time);
        _source = new FakePing(_tracker, _time);
    }

    private string Status => _tracker.Snapshot()[SourceKeys.EnergyMonitor].Status;

    private async Task PingFor(TimeSpan duration)
    {
        for (var elapsed = TimeSpan.Zero; elapsed < duration; elapsed += TimeSpan.FromSeconds(15))
        {
            _time.Advance(TimeSpan.FromSeconds(15));
            await _source.CheckAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Answering_a_ping_is_online()
    {
        await _source.CheckAsync(CancellationToken.None);

        Assert.Equal(SourceHealth.Online, Status);
    }

    [Fact]
    public async Task A_few_lost_pings_raise_nothing()
    {
        await _source.CheckAsync(CancellationToken.None);

        _source.Answer = () => false;
        await PingFor(TimeSpan.FromMinutes(3));

        Assert.Equal(SourceHealth.Online, Status);
    }

    [Fact]
    public async Task Silence_past_three_minutes_is_offline_until_it_answers_again()
    {
        await _source.CheckAsync(CancellationToken.None);
        var lastHeard = _time.GetUtcNow();

        _source.Answer = () => false;
        await PingFor(TimeSpan.FromMinutes(3.25));

        Assert.Equal(SourceHealth.Offline, Status);
        Assert.Equal(lastHeard, _tracker.LastMessageAt(SourceKeys.EnergyMonitor));

        _source.Answer = () => true;
        await PingFor(TimeSpan.FromSeconds(15));

        Assert.Equal(SourceHealth.Online, Status);
    }

    [Fact]
    public async Task A_ping_that_cannot_be_sent_counts_as_no_answer_and_does_not_stop_the_checks()
    {
        _source.Answer = () => throw new PingException("no route");
        await _source.CheckAsync(CancellationToken.None);
        Assert.Equal(SourceHealth.Offline, Status);

        _source.Answer = () => true;
        await _source.CheckAsync(CancellationToken.None);
        Assert.Equal(SourceHealth.Online, Status);
    }

    [Fact]
    public async Task It_keeps_pinging_after_a_failure_until_it_is_stopped()
    {
        var pings = 0;
        _source.Answer = () => Interlocked.Increment(ref pings) == 1 ? throw new PingException("no route") : true;

        await _source.StartAsync(CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Volatile.Read(ref pings) < 3 && DateTime.UtcNow < deadline)
        {
            _time.Advance(TimeSpan.FromSeconds(15));
            await Task.Delay(10);
        }

        await _source.StopAsync(CancellationToken.None);
        Assert.True(_source.ExecuteTask!.IsCompletedSuccessfully);
        var stoppedAt = Volatile.Read(ref pings);
        Assert.True(stoppedAt >= 3);

        _time.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(50);
        Assert.Equal(stoppedAt, Volatile.Read(ref pings));
    }
}
