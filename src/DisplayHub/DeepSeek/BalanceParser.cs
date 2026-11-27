using System.Globalization;
using System.Text.Json;

namespace DeepSeekCost;

public static class BalanceParser
{
    public static BalanceSnapshot Parse(
        string json,
        string preferredCurrency,
        DateTimeOffset capturedAt)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (!root.TryGetProperty("balance_infos", out var infos) ||
            infos.ValueKind != JsonValueKind.Array)
        {
            throw new DeepSeekApiException("余额响应缺少 balance_infos 字段。");
        }

        var entries = new List<(string? Currency, decimal Total, decimal Granted, decimal ToppedUp)>();
        foreach (var item in infos.EnumerateArray())
        {
            entries.Add((
                GetString(item, "currency"),
                GetDecimal(item, "total_balance"),
                GetDecimal(item, "granted_balance"),
                GetDecimal(item, "topped_up_balance")));
        }

        if (entries.Count == 0)
        {
            throw new DeepSeekApiException("余额响应中没有可用的币种。");
        }

        var chosen = entries.FirstOrDefault(entry =>
            string.Equals(entry.Currency, preferredCurrency, StringComparison.OrdinalIgnoreCase));
        if (chosen.Currency is null)
        {
            chosen = entries[0];
        }

        var isAvailable = root.TryGetProperty("is_available", out var available) &&
            available.ValueKind == JsonValueKind.True;

        return new BalanceSnapshot(
            CapturedAt: capturedAt,
            Currency: chosen.Currency!,
            Total: chosen.Total,
            Granted: chosen.Granted,
            ToppedUp: chosen.ToppedUp,
            IsAvailable: isAvailable);
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static decimal GetDecimal(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return 0m;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(
                value.GetString(),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var parsed) => parsed,
            _ => 0m
        };
    }
}
