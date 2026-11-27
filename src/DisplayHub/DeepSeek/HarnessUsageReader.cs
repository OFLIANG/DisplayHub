using System.IO;
using System.Text;
using System.Text.Json;
using ZstdSharp;

namespace DeepSeekCost;

public sealed record HarnessUsageSnapshot(
    decimal TodayCost,
    decimal TotalCost,
    IReadOnlyList<DailyPoint> Daily,
    int DaysWithUsage,
    int UsageRecords,
    int SkippedRecords,
    string? Warning)
{
    public static HarnessUsageSnapshot Empty(string? warning = null) => new(
        TodayCost: 0m,
        TotalCost: 0m,
        Daily: Array.Empty<DailyPoint>(),
        DaysWithUsage: 0,
        UsageRecords: 0,
        SkippedRecords: 0,
        Warning: warning);
}

/// <summary>
/// Reads the local DeepSeek Harness session log
/// (<c>~/.dsh/sessions/**/session.v4.jsonl.zstd</c>) and converts each LLM
/// call's token usage into cost with the official price table.
/// </summary>
public sealed class HarnessUsageReader
{
    private readonly object _sync = new();
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _root;

    public HarnessUsageReader(string? root = null)
    {
        _root = root ??
            Environment.GetEnvironmentVariable("DEEPSEEKCOST_DSH_HOME") ??
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".dsh");
    }

    public string Root => _root;

    public HarnessUsageSnapshot Read(DateTimeOffset now, int days = 14)
    {
        days = Math.Clamp(days, 1, 90);

        lock (_sync)
        {
            if (!Directory.Exists(_root))
            {
                return HarnessUsageSnapshot.Empty($"未找到 DSH 数据目录：{_root}");
            }

            string[] files;
            try
            {
                files = Directory.EnumerateFiles(
                        _root,
                        "session.v4.jsonl.zstd",
                        SearchOption.AllDirectories)
                    .ToArray();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                return HarnessUsageSnapshot.Empty($"无法读取 DSH 会话目录：{exception.Message}");
            }

            if (files.Length == 0)
            {
                return HarnessUsageSnapshot.Empty("未找到 DSH 会话文件（session.v4.jsonl.zstd）。");
            }

            var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var daily = new Dictionary<DateOnly, decimal>();
            var warning = default(string);
            decimal total = 0m;
            var records = 0;
            var skipped = 0;

            foreach (var path in files)
            {
                alive.Add(path);

                FileInfo info;
                try
                {
                    info = new FileInfo(path);
                    if (!info.Exists)
                    {
                        continue;
                    }
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                    warning = Append(warning, $"跳过无法访问的会话：{Path.GetFileName(path)}");
                    continue;
                }

                var stamp = new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks);
                if (!_cache.TryGetValue(path, out var cached) || cached.Stamp != stamp)
                {
                    try
                    {
                        cached = new CacheEntry(stamp, Parse(path));
                        _cache[path] = cached;
                    }
                    catch (Exception exception)
                    {
                        warning = Append(warning, $"跳过一个无法解析的会话：{exception.Message}");
                        continue;
                    }
                }

                foreach (var record in cached.Records)
                {
                    var cost = DeepSeekPricing.Cost(
                        record.Model,
                        record.InputTokens,
                        record.CacheReadTokens,
                        record.OutputTokens,
                        record.Time);

                    if (cost is null)
                    {
                        skipped++;
                        continue;
                    }

                    records++;
                    total += cost.Value;
                    var date = DeepSeekPricing.ChinaDate(record.Time);
                    daily[date] = daily.GetValueOrDefault(date) + cost.Value;
                }
            }

            foreach (var stale in _cache.Keys.Where(path => !alive.Contains(path)).ToArray())
            {
                _cache.Remove(stale);
            }

            if (records == 0)
            {
                warning = Append(warning, "会话中没有可识别的 DeepSeek 用量记录。");
            }
            else if (skipped > 0)
            {
                warning = Append(warning, $"{skipped} 条记录使用未知模型，未计入费用。");
            }

            var today = DeepSeekPricing.ChinaDate(now);
            var points = new List<DailyPoint>(days);
            for (var offset = days - 1; offset >= 0; offset--)
            {
                var date = today.AddDays(-offset);
                points.Add(new DailyPoint(date, daily.GetValueOrDefault(date)));
            }

            return new HarnessUsageSnapshot(
                TodayCost: daily.GetValueOrDefault(today),
                TotalCost: total,
                Daily: points,
                DaysWithUsage: daily.Count(pair => pair.Value > 0m),
                UsageRecords: records,
                SkippedRecords: skipped,
                Warning: warning);
        }
    }

    private static IReadOnlyList<UsageRecord> Parse(string path)
    {
        var records = new List<UsageRecord>();

        using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite);
        using var decompression = new DecompressionStream(file);
        using var reader = new StreamReader(decompression, Encoding.UTF8);

        while (reader.ReadLine() is { } line)
        {
            if (!line.Contains("\"usage\"", StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!root.TryGetProperty("time", out var timeElement) ||
                    !timeElement.TryGetInt64(out var milliseconds) ||
                    !root.TryGetProperty("data", out var data) ||
                    data.ValueKind != JsonValueKind.Object ||
                    !data.TryGetProperty("usage", out var usage) ||
                    usage.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var input = GetInt(usage, "inputTokens");
                var cacheRead = GetInt(usage, "cacheReadTokens");
                var output = GetInt(usage, "outputTokens");
                if (input + cacheRead + output == 0)
                {
                    continue;
                }

                records.Add(new UsageRecord(
                    Time: DateTimeOffset.FromUnixTimeMilliseconds(milliseconds),
                    Model: GetModel(data),
                    InputTokens: input,
                    CacheReadTokens: cacheRead,
                    OutputTokens: output));
            }
            catch (JsonException)
            {
                // A line can be partially written while the session is active.
            }
        }

        return records;
    }

    private static string GetModel(JsonElement data)
    {
        if (data.TryGetProperty("message", out var message) &&
            message.ValueKind == JsonValueKind.Object &&
            message.TryGetProperty("source", out var source) &&
            source.ValueKind == JsonValueKind.Object &&
            TryGetString(source, "model", out var model))
        {
            return model;
        }

        if (data.TryGetProperty("body", out var body) &&
            body.ValueKind == JsonValueKind.Object &&
            TryGetString(body, "model", out model))
        {
            return model;
        }

        if (TryGetString(data, "model", out model))
        {
            return model;
        }

        return "unknown";
    }

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        if (element.TryGetProperty(name, out var property) &&
            property.ValueKind == JsonValueKind.String &&
            property.GetString() is { Length: > 0 } text)
        {
            value = text;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number)
            ? Math.Max(0, number)
            : 0;

    private static string Append(string? current, string message) =>
        string.IsNullOrEmpty(current) ? message : $"{current} {message}";

    private readonly record struct FileStamp(long Length, long Ticks);

    private sealed record CacheEntry(FileStamp Stamp, IReadOnlyList<UsageRecord> Records);

    private readonly record struct UsageRecord(
        DateTimeOffset Time,
        string Model,
        int InputTokens,
        int CacheReadTokens,
        int OutputTokens);
}
