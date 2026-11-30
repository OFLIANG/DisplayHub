using System.Text.Json;

namespace CodexBridge.Scenes;

public sealed record SceneDescriptor(
    string Id,
    string Title,
    string DeviceTitle,
    string Shortcut);

public static class SceneCatalog
{
    public static IReadOnlyList<SceneDescriptor> Defaults { get; } = new[]
    {
        new SceneDescriptor("clock", "时钟 / 日期", "CLOCK", "Ctrl+Alt+1"),
        new SceneDescriptor("system", "电脑状态", "SYSTEM", "Ctrl+Alt+2"),
        new SceneDescriptor("deepseek", "DeepSeek 费用", "DEEPSEEK", "Ctrl+Alt+3"),
        new SceneDescriptor("codex", "Codex 额度", "CODEX", "Ctrl+Alt+4"),
        new SceneDescriptor("maimemo", "墨墨背单词", "MAIMEMO", "Ctrl+Alt+5")
    };

    public static IReadOnlyList<SceneDescriptor> All { get; private set; } = Defaults;

    public static SceneDescriptor? Find(string id) =>
        All.FirstOrDefault(scene => string.Equals(scene.Id, id, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<SceneDescriptor> FromLayout(SceneLayoutSettings layout)
    {
        var normalized = layout.Normalize();
        return normalized.Order
            .Select(id => Defaults.First(scene =>
                string.Equals(scene.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Select(scene => scene with
            {
                Shortcut = normalized.Shortcuts[scene.Id]
            })
            .ToArray();
    }

    public static void Configure(IReadOnlyList<SceneDescriptor> scenes)
    {
        if (scenes.Count != Defaults.Count ||
            scenes.Select(scene => scene.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Defaults.Count)
        {
            throw new ArgumentException("Scene layout must contain every scene exactly once.", nameof(scenes));
        }

        All = scenes.ToArray();
    }
}

/// <summary>
/// Compact device scene. It has to stay below the 125-byte BLE payload limit.
/// The firmware knows how to render each id; the PC only sends values.
/// </summary>
public sealed record ScenePacket(
    string Id,
    string Primary,
    string Unit = "",
    string Metric1 = "",
    string Metric2 = "",
    string Metric3 = "",
    string Status = "online",
    string Footer = "",
    bool Peak = false,
    string ClockMode = "",
    string PeakText = "")
{
    public string ToJson()
    {
        var payload = new Dictionary<string, object?>
        {
            ["v"] = 2,
            ["op"] = "scene",
            ["id"] = Id,
            ["p"] = Primary
        };

        Add(payload, "u", Unit);
        Add(payload, "m1", Metric1);
        Add(payload, "m2", Metric2);
        Add(payload, "m3", Metric3);
        Add(payload, "s", Status);
        Add(payload, "f", Footer);
        Add(payload, "cm", ClockMode);
        Add(payload, "pt", PeakText);
        if (Peak)
        {
            payload["pk"] = 1;
        }

        return JsonSerializer.Serialize(payload);
    }

    public static string SelectJson(string id) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["v"] = 2,
            ["op"] = "select",
            ["id"] = id
        });

    private static void Add(IDictionary<string, object?> payload, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            payload[key] = value;
        }
    }
}
