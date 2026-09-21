using Microsoft.Extensions.Time.Testing;
using RvMonitor.Server.Commands;
using RvMonitor.Server.Sources.Controllers;

namespace RvMonitor.Tests;

/// <summary>
/// The override and User Control replies come back on a topic every client of the broker hears, so the
/// request id is the only thing that makes a reply ours.
/// </summary>
public class CorrelatedReplyTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Stands in for a source's reply event, the way CommandService wires it up.</summary>
    private sealed class ReplyTopic
    {
        public event Action<TankOverrideResultDto>? Received;

        public int Listeners => Received?.GetInvocationList().Length ?? 0;

        public void Deliver(TankOverrideResultDto reply) => Received?.Invoke(reply);
    }

    private static Task<Correlated<TankOverrideResultDto>> Send(
        ReplyTopic topic,
        TimeProvider time,
        Func<CancellationToken, Task<bool>>? publish = null,
        Func<CancellationToken, Task>? onNoReply = null) =>
        CorrelatedReply.SendAsync<TankOverrideResultDto>(
            "ours",
            reply => reply.RequestId,
            handler => topic.Received += handler,
            handler => topic.Received -= handler,
            publish ?? (_ => Task.FromResult(true)),
            Timeout,
            time,
            CancellationToken.None,
            onNoReply);

    private static TankOverrideResultDto Reply(string? requestId, bool success = true) =>
        new(requestId, success, [], null);

    [Fact]
    public async Task A_reply_to_somebody_elses_request_is_not_taken_as_ours()
    {
        var topic = new ReplyTopic();
        var time = new FakeTimeProvider();

        var sending = Send(topic, time);
        topic.Deliver(Reply("theirs", success: false));
        topic.Deliver(Reply(null, success: false));

        Assert.False(sending.IsCompleted);

        topic.Deliver(Reply("ours"));
        var sent = await sending;

        Assert.True(sent.Published);
        Assert.Equal("ours", sent.Reply!.RequestId);
        Assert.True(sent.Reply.Success);
    }

    [Fact]
    public async Task No_reply_in_time_is_published_but_unanswered_not_a_failure()
    {
        var topic = new ReplyTopic();
        var time = new FakeTimeProvider();

        var sending = Send(topic, time);
        time.Advance(Timeout);
        var sent = await sending;

        // The caller goes on to re-read the status; nothing here decides the command failed.
        Assert.True(sent.Published);
        Assert.Null(sent.Reply);
    }

    [Fact]
    public async Task A_reply_that_is_only_late_still_wins_over_the_status()
    {
        var topic = new ReplyTopic();
        var time = new FakeTimeProvider();
        var reread = new TaskCompletionSource();

        var sending = Send(topic, time, onNoReply: _ => reread.Task);
        time.Advance(Timeout);

        // The refusal lands while the status is being re-read, and it is still the controller's own answer.
        topic.Deliver(Reply("ours", success: false));
        reread.SetResult();
        var sent = await sending;

        Assert.NotNull(sent.Reply);
        Assert.False(sent.Reply.Success);
    }

    [Fact]
    public async Task The_fallback_runs_only_when_no_reply_came()
    {
        var topic = new ReplyTopic();
        var time = new FakeTimeProvider();
        var fallbacks = 0;

        var answered = Send(topic, time, onNoReply: _ => { fallbacks++; return Task.CompletedTask; });
        topic.Deliver(Reply("ours"));
        await answered;
        Assert.Equal(0, fallbacks);

        var unanswered = Send(topic, time, onNoReply: _ => { fallbacks++; return Task.CompletedTask; });
        time.Advance(Timeout);
        var sent = await unanswered;
        Assert.Equal(1, fallbacks);
        Assert.Null(sent.Reply);
    }

    [Fact]
    public async Task A_request_that_never_left_says_so()
    {
        var topic = new ReplyTopic();

        var sent = await Send(topic, new FakeTimeProvider(), _ => Task.FromResult(false));

        Assert.False(sent.Published);
        Assert.Null(sent.Reply);
    }

    [Fact]
    public async Task A_reply_that_beats_the_publish_returning_is_still_caught()
    {
        var topic = new ReplyTopic();

        // The controller can answer before PublishAsync has returned, so the listener must already be there.
        var sent = await Send(topic, new FakeTimeProvider(), _ =>
        {
            topic.Deliver(Reply("ours"));
            return Task.FromResult(true);
        });

        Assert.NotNull(sent.Reply);
    }

    [Fact]
    public async Task It_stops_listening_however_it_ends()
    {
        var topic = new ReplyTopic();
        var time = new FakeTimeProvider();

        var answered = Send(topic, time);
        topic.Deliver(Reply("ours"));
        await answered;

        var unanswered = Send(topic, time);
        time.Advance(Timeout);
        await unanswered;

        await Send(topic, time, _ => Task.FromResult(false));

        Assert.Equal(0, topic.Listeners);
    }
}
