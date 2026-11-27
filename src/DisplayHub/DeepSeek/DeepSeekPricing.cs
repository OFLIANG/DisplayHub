namespace DeepSeekCost;

/// <summary>
/// Official DeepSeek list prices (CNY per million tokens) as of 2026-10-26.
/// Peak hours are Beijing time, Monday-Friday 09:00-12:00 and 14:00-18:00.
/// Chinese statutory holidays are not modelled; such days are charged as peak.
/// </summary>
public static class DeepSeekPricing
{
    private static readonly TimeZoneInfo ChinaTime = ResolveChinaTimeZone();

    private static readonly Price Flash = new(
        CacheHit: 0.02m,
        CacheMiss: 1.00m,
        Output: 4.00m);

    private static readonly Price Pro = new(
        CacheHit: 0.15m,
        CacheMiss: 4.50m,
        Output: 13.50m);

    public static TimeZoneInfo ChinaTimeZone => ChinaTime;

    public static decimal? Cost(
        string? model,
        int inputTokens,
        int cacheReadTokens,
        int outputTokens,
        DateTimeOffset time)
    {
        var price = PriceFor(model);
        if (price is null)
        {
            return null;
        }

        if (IsPeak(time))
        {
            price = price.Value with
            {
                CacheHit = price.Value.CacheHit * 2m,
                CacheMiss = price.Value.CacheMiss * 2m,
                Output = price.Value.Output * 2m
            };
        }

        return (inputTokens * price.Value.CacheMiss +
                cacheReadTokens * price.Value.CacheHit +
                outputTokens * price.Value.Output) / 1_000_000m;
    }

    public static bool IsPeak(DateTimeOffset time)
    {
        var local = TimeZoneInfo.ConvertTime(time, ChinaTime);
        if (local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return false;
        }

        var minutes = local.Hour * 60 + local.Minute;
        return (minutes >= 9 * 60 && minutes < 12 * 60) ||
               (minutes >= 14 * 60 && minutes < 18 * 60);
    }

    public static DateOnly ChinaDate(DateTimeOffset time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, ChinaTime).DateTime);

    private static Price? PriceFor(string? model)
    {
        var value = model?.Trim().ToLowerInvariant() ?? string.Empty;
        if (value.Contains("pro", StringComparison.Ordinal))
        {
            return Pro;
        }

        if (value.Contains("flash", StringComparison.Ordinal))
        {
            return Flash;
        }

        return null;
    }

    private static TimeZoneInfo ResolveChinaTimeZone()
    {
        foreach (var id in new[] { "China Standard Time", "Asia/Shanghai" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "China Standard Time (fallback)",
            TimeSpan.FromHours(8),
            "China Standard Time",
            "China Standard Time");
    }

    private readonly record struct Price(
        decimal CacheHit,
        decimal CacheMiss,
        decimal Output);
}
