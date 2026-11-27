using CodexBridge.Models;

namespace CodexBridge.Services;

public interface IQuotaReader : IAsyncDisposable
{
    Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken);
}
