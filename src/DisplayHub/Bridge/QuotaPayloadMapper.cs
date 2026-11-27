using System.Globalization;
using CodexBridge.Models;

namespace CodexBridge.Bridge;

public static class QuotaPayloadMapper
{
    public static Esp32QuotaPayload Map(QuotaSnapshot snapshot, MonitorState state)
    {
        var refreshedAt = snapshot.RefreshedAt;
        var localRefresh = TimeZoneInfo.ConvertTimeFromUtc(
            refreshedAt.UtcDateTime, TimeZoneInfo.Local);
        var lastRefresh = localRefresh.ToString("HH:mm", CultureInfo.InvariantCulture);

        var plan = string.IsNullOrWhiteSpace(snapshot.CodexVersion)
            ? "Codex"
            : $"Codex {snapshot.CodexVersion}";

        var statusText = ToStatusCode(state.Status);

        return new Esp32QuotaPayload(
            Type: "quota",
            Version: 1,
            Plan: plan,
            LastRefresh: lastRefresh,
            FiveHour: MapWindow(snapshot.ShortWindow, statusText),
            Weekly: MapWindow(snapshot.LongWindow, statusText));
    }

    public static Esp32StatusPayload MapDeviceStatus(MonitorState state) =>
        new(Type: "status", Version: 1, Status: ToStatusCode(state.Status));

    public static BleStatusPayload MapBleStatus(MonitorState state) =>
        new(Version: 1, Status: ToStatusCode(state.Status));

    public static BleQuotaPayload MapBle(QuotaSnapshot snapshot, MonitorState state)
    {
        var refreshedAt = TimeZoneInfo.ConvertTimeFromUtc(
            snapshot.RefreshedAt.UtcDateTime, TimeZoneInfo.Local);

        return new BleQuotaPayload(
            Version: 1,
            LastRefresh: refreshedAt.ToString("HH:mm", CultureInfo.InvariantCulture),
            FiveHourRemaining: Remaining(snapshot.ShortWindow),
            FiveHourReset: ResetOrPlaceholder(snapshot.ShortWindow),
            WeeklyRemaining: Remaining(snapshot.LongWindow),
            WeeklyReset: ResetOrPlaceholder(snapshot.LongWindow),
            Status: ToStatusCode(state.Status));
    }

    private static Esp32WindowPayload MapWindow(QuotaWindow? window, string status)
    {
        if (window is null)
        {
            return new Esp32WindowPayload(0, 0, "--", status, "--");
        }

        var remaining = (int)Math.Clamp(Math.Round(window.RemainingPercent, MidpointRounding.AwayFromZero), 0m, 100m);
        var used = (int)Math.Clamp(Math.Round(window.UsedPercent, MidpointRounding.AwayFromZero), 0m, 100m);

        var reset = FormatReset(window);

        return new Esp32WindowPayload(
            Remaining: remaining,
            Used: used,
            Reset: reset,
            Status: status,
            Label: DeviceLabel(window));
    }

    /// <summary>
    /// The ST7789 uses Adafruit's ASCII-only default font, so device labels
    /// must never be localized ("5 小时窗口" renders as nothing).
    /// </summary>
    private static string DeviceLabel(QuotaWindow window)
    {
        var hours = window.WindowDuration.TotalHours;
        return hours <= 24
            ? $"{Math.Round(hours, MidpointRounding.AwayFromZero):0}H"
            : $"{Math.Round(window.WindowDuration.TotalDays, MidpointRounding.AwayFromZero):0}D";
    }

    private static int Remaining(QuotaWindow? window) => window is null
        ? 0
        : (int)Math.Clamp(
            Math.Round(window.RemainingPercent, MidpointRounding.AwayFromZero),
            0m,
            100m);

    private static string ResetOrPlaceholder(QuotaWindow? window) =>
        window is null ? "--" : FormatReset(window);

    private static string ToStatusCode(MonitorStatus status) => status switch
    {
        MonitorStatus.Online => "online",
        MonitorStatus.SignedOut => "signed_out",
        MonitorStatus.NotInstalled => "not_installed",
        MonitorStatus.Stale => "stale",
        MonitorStatus.Error => "error",
        _ => "starting"
    };

    private static string FormatReset(QuotaWindow window)
    {
        var localReset = TimeZoneInfo.ConvertTimeFromUtc(
            window.ResetsAt.UtcDateTime, TimeZoneInfo.Local);

        var duration = window.WindowDuration;
        return duration.TotalHours <= 6
            ? localReset.ToString("HH:mm", CultureInfo.InvariantCulture)
            : localReset.ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
    }
}
