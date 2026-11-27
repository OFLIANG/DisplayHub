namespace CodexBridge.Models;

public enum MonitorStatus
{
    Starting,
    Online,
    Stale,
    NotInstalled,
    SignedOut,
    Error
}

public sealed record MonitorState(
    MonitorStatus Status,
    QuotaSnapshot? Snapshot,
    string? UserMessage)
{
    public static MonitorState Starting { get; } =
        new(MonitorStatus.Starting, null, "正在连接 Codex…");
}
