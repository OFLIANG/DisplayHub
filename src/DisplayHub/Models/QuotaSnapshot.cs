namespace CodexBridge.Models;

public sealed record QuotaSnapshot(
    QuotaWindow? ShortWindow,
    QuotaWindow? LongWindow,
    string? RateLimitReachedType,
    DateTimeOffset RefreshedAt,
    string? CodexVersion);
