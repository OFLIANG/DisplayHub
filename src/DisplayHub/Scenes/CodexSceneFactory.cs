using System.Globalization;
using CodexBridge.Models;

namespace CodexBridge.Scenes;

public static class CodexSceneFactory
{
    public static ScenePacket From(MonitorState state)
    {
        var shortWindow = state.Snapshot?.ShortWindow;
        var longWindow = state.Snapshot?.LongWindow;

        var fiveHour = shortWindow is null
            ? 0
            : (int)Math.Clamp(
                Math.Round(shortWindow.RemainingPercent, MidpointRounding.AwayFromZero),
                0m,
                100m);
        var weekly = longWindow is null
            ? 0
            : (int)Math.Clamp(
                Math.Round(longWindow.RemainingPercent, MidpointRounding.AwayFromZero),
                0m,
                100m);

        return new ScenePacket(
            Id: "codex",
            Primary: fiveHour.ToString(CultureInfo.InvariantCulture),
            Unit: "%",
            Metric1: weekly.ToString(CultureInfo.InvariantCulture),
            Metric2: FormatReset(shortWindow),
            Metric3: FormatReset(longWindow),
            Status: StatusCode(state.Status),
            Footer: DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture));
    }

    private static string FormatReset(QuotaWindow? window)
    {
        if (window is null)
        {
            return "--";
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(
            window.ResetsAt.UtcDateTime,
            TimeZoneInfo.Local);

        return window.WindowDuration.TotalHours <= 6
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static string StatusCode(MonitorStatus status) => status switch
    {
        MonitorStatus.Online => "online",
        MonitorStatus.Stale => "stale",
        MonitorStatus.NotInstalled => "not_installed",
        MonitorStatus.SignedOut => "signed_out",
        MonitorStatus.Error => "error",
        _ => "starting"
    };
}
