using System.Globalization;
using CodexBridge.Models;

namespace CodexBridge.Codex;

public static class QuotaMapper
{
    public static QuotaSnapshot Map(
        RateLimitsDto value,
        DateTimeOffset refreshedAt,
        string? codexVersion)
    {
        var windows = new[] { MapWindow(value.Primary), MapWindow(value.Secondary) }
            .Where(window => window is not null)
            .Cast<QuotaWindow>()
            .OrderBy(window => window.WindowDuration)
            .ToArray();

        return new QuotaSnapshot(
            windows.ElementAtOrDefault(0),
            windows.ElementAtOrDefault(1),
            value.RateLimitReachedType,
            refreshedAt,
            codexVersion);
    }

    private static QuotaWindow? MapWindow(RateLimitWindowDto? value)
    {
        if (value?.UsedPercent is not decimal usedPercent ||
            value.WindowDurationMins is not int windowDurationMins ||
            value.ResetsAt is not long resetsAt)
        {
            return null;
        }

        var duration = TimeSpan.FromMinutes(windowDurationMins);

        return new QuotaWindow(
            usedPercent,
            Math.Clamp(100m - usedPercent, 0m, 100m),
            duration,
            DateTimeOffset.FromUnixTimeSeconds(resetsAt),
            FormatLabel(windowDurationMins, duration));
    }

    private static string FormatLabel(int windowDurationMins, TimeSpan duration) =>
        windowDurationMins switch
        {
            300 => "5 小时窗口",
            10_080 => "周窗口",
            _ when duration < TimeSpan.FromDays(1) =>
                string.Create(CultureInfo.InvariantCulture, $"{duration.TotalHours:0.#} 小时窗口"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{duration.TotalDays:0.#} 天窗口")
        };
}
