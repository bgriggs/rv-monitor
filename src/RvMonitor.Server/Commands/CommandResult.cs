namespace RvMonitor.Server.Commands;

/// <summary>
/// What became of a command. The design's flow is confirm → pending → applied | rejected, and "we could
/// not tell" is its own answer: the fuel pump and both result topics can lose a reply, and saying
/// "failed" when the device may well have acted would be worse than admitting the uncertainty.
/// </summary>
public sealed record CommandResult(bool Ok, string Message, bool Unknown = false)
{
    public static CommandResult Applied(string message) => new(true, message);

    public static CommandResult Rejected(string message) => new(false, message);

    public static CommandResult Unconfirmed(string message) => new(false, message, Unknown: true);

    /// <summary>
    /// A refusal in the device's own words. The controllers write theirs as log fragments — lowercase, no final
    /// stop — and the UI shows them verbatim under "Not applied", so they are made into sentences here, the one
    /// place a device's words become a result. The web cannot do it: it cannot tell those words from ours.
    /// </summary>
    /// <param name="fallback">Our own words, for a refusal that gave no reason.</param>
    public static CommandResult RefusedBy(IEnumerable<string?>? reasons, string fallback)
    {
        var sentences = (reasons ?? [])
            .Select(reason => reason?.Trim())
            .Where(reason => !string.IsNullOrEmpty(reason))
            .Select(reason => Sentence(reason!))
            .ToList();

        return Rejected(sentences.Count > 0 ? string.Join(' ', sentences) : fallback);
    }

    /// <summary>"at or below the 33 °F floor" → "At or below the 33 °F floor."</summary>
    internal static string Sentence(string text)
    {
        var capitalized = char.ToUpperInvariant(text[0]) + text[1..];
        return capitalized[^1] is '.' or '!' or '?' or '…' ? capitalized : capitalized + ".";
    }
}
