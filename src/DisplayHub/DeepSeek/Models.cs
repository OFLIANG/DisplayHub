namespace DeepSeekCost;

public static class MonitorModes
{
    public const string ApiKey = "apiKey";
    public const string Console = "console";
    public const string Harness = "harness";

    public static bool IsValid(string? mode) =>
        mode is ApiKey or Console or Harness;
}

public sealed record BalanceSnapshot(
    DateTimeOffset CapturedAt,
    string Currency,
    decimal Total,
    decimal Granted,
    decimal ToppedUp,
    bool IsAvailable);

public sealed record BalanceSample(
    DateTimeOffset Timestamp,
    string Currency,
    decimal Total,
    decimal ToppedUp);

public sealed record DailyPoint(
    DateOnly Date,
    decimal Amount);

public sealed record LedgerSummary(
    string Currency,
    decimal? Balance,
    decimal TodaySpend,
    decimal TotalSpend,
    decimal TotalTopUp,
    IReadOnlyList<DailyPoint> Daily,
    DateTimeOffset? LastSampleAt,
    int TrackedDays);

public sealed record ConsoleWallet(
    string Currency,
    decimal Balance,
    string Kind);

public sealed record ConsoleSummary(
    string Currency,
    decimal? Balance,
    decimal? TotalCost,
    IReadOnlyList<ConsoleWallet> Wallets);

public sealed record ConsoleCostPoint(
    DateTimeOffset Timestamp,
    string Currency,
    decimal Amount);

/// <summary>
/// Everything the dashboard needs. Secrets are deliberately absent.
/// </summary>
public sealed record DashboardState(
    string Mode,
    bool Configured,
    string Currency,
    decimal? Balance,
    decimal? TodaySpend,
    decimal? TotalSpend,
    bool TotalIsLifetime,
    decimal? TopUpTotal,
    DateTimeOffset? UpdatedAt,
    string? Error,
    string? Warning,
    IReadOnlyList<DailyPoint> Daily,
    int TrackedDays,
    string SourceLabel)
{
    public static DashboardState NotConfigured(string mode) => new(
        Mode: mode,
        Configured: false,
        Currency: "CNY",
        Balance: null,
        TodaySpend: null,
        TotalSpend: null,
        TotalIsLifetime: false,
        TopUpTotal: null,
        UpdatedAt: null,
        Error: null,
        Warning: null,
        Daily: Array.Empty<DailyPoint>(),
        TrackedDays: 0,
        SourceLabel: "未配置");
}

public sealed class DeepSeekApiException : Exception
{
    public DeepSeekApiException(string message, int? statusCode = null)
        : base(message)
    {
        StatusCode = statusCode;
    }

    public int? StatusCode { get; }
}
