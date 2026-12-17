using System.Text.Json;

namespace Capri.Desktop.Core.Ipc;

public sealed class BrainRpcException : Exception
{
    public string Code { get; }
    public bool Retryable { get; }

    public BrainRpcException(string code, string message, bool retryable = false)
        : base($"[{code}] {message}")
    {
        Code = code;
        Retryable = retryable;
    }
}

public sealed record BrainEvent(
    string RequestId,
    string EventType,
    JsonElement Data);

public sealed record BrainResponse(
    string RequestId,
    bool Ok,
    JsonElement Result);

public sealed record ChatAttachment(
    string Path,
    string? Kind = null);
