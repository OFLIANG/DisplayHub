using System.Text.Json.Serialization;

namespace CodexBridge.Bridge;

/// <summary>
/// Compact BLE payload. Keeping this below the negotiated ATT payload avoids
/// long-write incompatibilities between Windows and ESP32 NimBLE.
/// </summary>
public sealed record BleQuotaPayload(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("t")] string LastRefresh,
    [property: JsonPropertyName("h")] int FiveHourRemaining,
    [property: JsonPropertyName("hr")] string FiveHourReset,
    [property: JsonPropertyName("w")] int WeeklyRemaining,
    [property: JsonPropertyName("wr")] string WeeklyReset,
    [property: JsonPropertyName("s")] string Status);

/// <summary>
/// Compact status-only payload. Kept separate from <see cref="BleQuotaPayload"/>
/// so an old firmware can never mistake it for a quota sample with value 0.
/// </summary>
public sealed record BleStatusPayload(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("st")] string Status);
