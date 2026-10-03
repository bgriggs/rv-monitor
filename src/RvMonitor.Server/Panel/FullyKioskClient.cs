using Microsoft.Extensions.Options;
using RvMonitor.Server.Options;

namespace RvMonitor.Server.Panel;

/// <summary>
/// Talks to Fully Kiosk Browser's Remote Admin REST interface on the wall tablet. Every command is a GET
/// of <c>http://tablet:2323/?cmd=…&amp;password=…</c>.
///
/// No failure here is allowed to matter to the dashboard. The tablet may be unplugged, asleep on a dead
/// battery or simply not bought yet, and none of that is a reason to fail a state broadcast — so every
/// failure is logged and swallowed. What it does not do is pretend: <see cref="WakeAsync"/> reports
/// whether the tablet actually took the alarm, because the caller retries the ones it did not.
/// </summary>
public sealed class FullyKioskClient(
    IHttpClientFactory factory,
    IOptions<PanelOptions> options,
    ILogger<FullyKioskClient> logger)
{
    /// <summary>
    /// The named client. It is registered with its logging removed, because the factory's default handler
    /// logs the whole request URI at Information — and the Remote Admin password is in the query string.
    /// </summary>
    public const string HttpClientName = "wall-panel";

    /// <summary>
    /// Wakes the screen, brings it out of the dimmed screensaver, puts the alarm's card in front of whoever
    /// is standing there, and says it out loud. In that order: loading the URL first would paint it behind a
    /// dark screen, and speaking first would talk to an empty room.
    /// </summary>
    /// <returns>
    /// True only when the tablet both woke and loaded the right screen. Speech is best effort — an alarm
    /// that is showing but silent has still been delivered, and retrying it would light the screen again
    /// for someone already standing in front of it.
    /// </returns>
    public async Task<bool> WakeAsync(PanelAlarm alarm, CancellationToken cancellationToken)
    {
        var panel = options.Value;

        // One budget for the whole wake, not per command: what matters is that someone is looking at the
        // right screen soon, and four separate deadlines could add up to half a minute.
        var seconds = Math.Max(1, panel.TimeoutSeconds);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(TimeSpan.FromSeconds(seconds));

        if (!await SendAsync("screenOn", null, attempt.Token, cancellationToken))
        {
            // The tablet is not answering; the rest would only repeat the same failure into the log.
            return false;
        }

        // The screensaver dims the screen to save the tablet's battery, and turning the screen on does not
        // undo that: measured on the real tablet, brightness stayed at 20 of 255 until this was sent. Without
        // it an alarm lights the panel at a level meant for an empty room, next to invisible in the dark —
        // exactly when it is read. After screenOn rather than before, so a slow tablet spends the budget on
        // the reachability check that decides everything, not on this. Not fatal: there may be nothing to
        // stop, and the wake still has to go out.
        await SendAsync("stopScreensaver", null, attempt.Token, cancellationToken);

        var url = panel.PanelUrl;
        if (!string.IsNullOrEmpty(alarm.Area))
        {
            url += (url.Contains('?') ? "&" : "?") + "focus=" + Uri.EscapeDataString(alarm.Area);
        }

        if (!await SendAsync("loadUrl", new Dictionary<string, string> { ["url"] = url }, attempt.Token, cancellationToken))
        {
            return false;
        }

        if (panel.Speak)
        {
            await SendAsync(
                "textToSpeech",
                new Dictionary<string, string> { ["text"] = alarm.Spoken },
                attempt.Token,
                cancellationToken);
        }

        return true;
    }

    /// <summary>
    /// Reloads the panel, quietly. Called when this process starts, because a deploy leaves the tablet
    /// running the JavaScript bundle it loaded weeks ago: the state feed reconnects by itself and the
    /// screen looks perfectly healthy, so old code against a new server is a fault nobody would see.
    ///
    /// Quietly is the point — it does not turn the screen on, stop the screensaver or speak. Deploys happen
    /// when they happen, and nobody should be woken at 2 am because the dashboard was updated. Loading the
    /// page behind a dimmed screensaver is exactly right: it is ready by the time anyone looks.
    /// </summary>
    public async Task<bool> RefreshAsync(CancellationToken cancellationToken)
    {
        var panel = options.Value;

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, panel.TimeoutSeconds)));

        return await SendAsync(
            "loadUrl",
            new Dictionary<string, string> { ["url"] = panel.PanelUrl },
            attempt.Token,
            cancellationToken);
    }

    /// <param name="attempt">Canceled by the wake's deadline as well as by shutdown.</param>
    /// <param name="shutdown">
    /// Canceled only by shutdown. The two are separate because a timed-out tablet is an ordinary Tuesday
    /// and must be swallowed, while a shutdown has to propagate.
    /// </param>
    private async Task<bool> SendAsync(
        string command,
        IReadOnlyDictionary<string, string>? arguments,
        CancellationToken attempt,
        CancellationToken shutdown)
    {
        var panel = options.Value;
        var query = new List<string>
        {
            "cmd=" + Uri.EscapeDataString(command),
            "password=" + Uri.EscapeDataString(panel.Password),
            "type=json",
        };

        foreach (var (key, value) in arguments ?? new Dictionary<string, string>())
        {
            query.Add(Uri.EscapeDataString(key) + "=" + Uri.EscapeDataString(value));
        }

        var uri = $"http://{panel.Host}:{panel.Port}/?{string.Join("&", query)}";

        try
        {
            using var client = factory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(uri, attempt);
            if (!response.IsSuccessStatusCode)
            {
                // Never log the URI: it carries the Remote Admin password.
                logger.LogWarning("Wall panel refused {Command}: HTTP {Status}", command, (int)response.StatusCode);
                return false;
            }

            return true;
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Includes the timeout: the tablet is off, asleep or unreachable. Not our problem to solve here.
            logger.LogWarning(ex, "Could not reach the wall panel to send {Command}", command);
            return false;
        }
    }
}
