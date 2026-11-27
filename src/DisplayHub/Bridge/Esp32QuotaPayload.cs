namespace CodexBridge.Bridge;

public sealed record Esp32WindowPayload(
    int Remaining,
    int Used,
    string Reset,
    string Status,
    string Label);

public sealed record Esp32QuotaPayload(
    string Type,
    int Version,
    string Plan,
    string LastRefresh,
    Esp32WindowPayload FiveHour,
    Esp32WindowPayload Weekly);

/// <summary>
/// Status-only payload. Used when there is no quota snapshot yet, so the
/// device can explain "signed out" or "not installed" instead of showing
/// a blank/stale screen.
/// </summary>
public sealed record Esp32StatusPayload(
    string Type,
    int Version,
    string Status);