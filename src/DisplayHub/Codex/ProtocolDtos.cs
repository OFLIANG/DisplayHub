namespace CodexBridge.Codex;

public sealed record AccountReadResponse(
    AccountDto? Account,
    bool RequiresOpenaiAuth);

public sealed record AccountDto(
    string Type,
    string? Email,
    string? PlanType);

public sealed record RateLimitsReadResponse(
    RateLimitsDto? RateLimits,
    Dictionary<string, RateLimitsDto?>? RateLimitsByLimitId);

public sealed record RateLimitWindowDto(
    decimal? UsedPercent,
    int? WindowDurationMins,
    long? ResetsAt);

public sealed record RateLimitsDto(
    RateLimitWindowDto? Primary,
    RateLimitWindowDto? Secondary,
    string? RateLimitReachedType);
