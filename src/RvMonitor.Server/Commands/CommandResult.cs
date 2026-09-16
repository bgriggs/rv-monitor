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
}
