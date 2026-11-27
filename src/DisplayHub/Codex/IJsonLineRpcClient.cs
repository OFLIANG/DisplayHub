using System.Text.Json;

namespace CodexBridge.Codex;

public interface IJsonLineRpcClient : IAsyncDisposable
{
    Task<JsonElement> RequestAsync(
        string method,
        object? parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken);

    Task NotifyAsync(
        string method,
        object? parameters,
        CancellationToken cancellationToken);
}
