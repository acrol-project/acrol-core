namespace Acrol.Backends;

/// <summary>Something the player has to know about or solve. The message is shown as it is.</summary>
/// <param name="code">One of the error codes in docs/backend-protocol.md.</param>
public sealed class BackendException(string message, string code = "failed") : Exception(message)
{
    public string Code { get; } = code;
}
