namespace RvMonitor.Server.Commands;

/// <summary>What came of a request sent on a topic whose replies carry the request's id.</summary>
/// <param name="Published">False when the request never left, because the broker was not connected.</param>
/// <param name="Reply">The reply to this request, or null when none arrived in time.</param>
public sealed record Correlated<TReply>(bool Published, TReply? Reply) where TReply : class;

/// <summary>
/// Sends one request and waits for the reply that carries its id. Every client of a broker hears every
/// reply, so one answering somebody else's request — a second browser, a script on the LAN — is ignored
/// rather than taken as ours. That is also why no gate is needed here, unlike the settings topics whose
/// replies carry no id and so allow only one edit in flight.
/// </summary>
public static class CorrelatedReply
{
    /// <param name="onNoReply">
    /// Runs when the timeout passes with no reply — re-reading the device's status, typically — while this
    /// is still listening. A reply that was only late and lands meanwhile is then still the answer: the
    /// device's own word, refusal included, beats anything inferred from its status.
    /// </param>
    public static async Task<Correlated<TReply>> SendAsync<TReply>(
        string requestId,
        Func<TReply, string?> requestIdOf,
        Action<Action<TReply>> subscribe,
        Action<Action<TReply>> unsubscribe,
        Func<CancellationToken, Task<bool>> publish,
        TimeSpan timeout,
        TimeProvider time,
        CancellationToken ct,
        Func<CancellationToken, Task>? onNoReply = null) where TReply : class
    {
        var completion = new TaskCompletionSource<TReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(TReply reply)
        {
            if (requestIdOf(reply) == requestId)
            {
                completion.TrySetResult(reply);
            }
        }

        // Listening before publishing, so a quick reply cannot arrive before anyone is waiting for it.
        subscribe(Handler);
        try
        {
            if (!await publish(ct))
            {
                return new Correlated<TReply>(false, null);
            }

            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delay = Task.Delay(timeout, time, timer.Token);
            var completed = await Task.WhenAny(completion.Task, delay);
            await timer.CancelAsync();
            ct.ThrowIfCancellationRequested();

            if (completed != completion.Task && onNoReply is not null)
            {
                await onNoReply(ct);
            }

            return new Correlated<TReply>(true, completion.Task.IsCompleted ? await completion.Task : null);
        }
        finally
        {
            unsubscribe(Handler);
        }
    }
}
