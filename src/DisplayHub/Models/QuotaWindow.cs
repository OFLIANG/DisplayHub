namespace CodexBridge.Models;

public sealed record QuotaWindow(
    decimal UsedPercent,
    decimal RemainingPercent,
    TimeSpan WindowDuration,
    DateTimeOffset ResetsAt,
    string Label);
