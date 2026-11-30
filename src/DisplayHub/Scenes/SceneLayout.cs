using System.IO;
using System.Text.Json;

namespace CodexBridge.Scenes;

public sealed record SceneLayoutSettings(
    List<string> Order,
    Dictionary<string, string> Shortcuts)
{
    public static SceneLayoutSettings Default { get; } = new(
        SceneCatalog.Defaults.Select(scene => scene.Id).ToList(),
        SceneCatalog.Defaults.ToDictionary(scene => scene.Id, scene => scene.Shortcut));

    public SceneLayoutSettings Normalize()
    {
        var valid = SceneCatalog.Defaults
            .Select(scene => scene.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var id in Order ?? [])
        {
            if (valid.Contains(id) &&
                !order.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                order.Add(id);
            }
        }

        foreach (var scene in SceneCatalog.Defaults)
        {
            if (!order.Contains(scene.Id, StringComparer.OrdinalIgnoreCase))
            {
                order.Add(scene.Id);
            }
        }

        var shortcuts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in SceneCatalog.Defaults)
        {
            var value = Shortcuts is not null &&
                        Shortcuts.TryGetValue(scene.Id, out var configured) &&
                        !string.IsNullOrWhiteSpace(configured)
                ? configured.Trim()
                : scene.Shortcut;
            shortcuts[scene.Id] = value;
        }

        return new SceneLayoutSettings(order, shortcuts);
    }
}

public sealed class SceneLayoutStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _filePath;

    public SceneLayoutStore()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CodexBridge");
        Directory.CreateDirectory(directory);
        _filePath = Path.Combine(directory, "scene-layout.json");
    }

    public SceneLayoutSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return SceneLayoutSettings.Default;
            }

            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize<SceneLayoutSettings>(json, Options);
            return (settings ?? SceneLayoutSettings.Default).Normalize();
        }
        catch
        {
            return SceneLayoutSettings.Default;
        }
    }

    public void Save(SceneLayoutSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        File.WriteAllText(
            _filePath,
            JsonSerializer.Serialize(settings.Normalize(), Options));
    }
}
