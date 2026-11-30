using System.IO;
using System.Text.Json;

namespace CodexBridge.Services;

public sealed record ShortcutSettings(
    string Reveal = "Ctrl+Alt+Space",
    string Know = "Ctrl+Alt+Q",
    string Vague = "Ctrl+Alt+W",
    string Forget = "Ctrl+Alt+E",
    string Exit = "Ctrl+Alt+X",
    string EnterMaimemo = "Ctrl+Alt+M",
    string Previous = "Ctrl+Alt+Z")
{
    public static ShortcutSettings Default { get; } = new();

    public ShortcutSettings Normalize()
    {
        return new ShortcutSettings(
            Normalize(Reveal, Default.Reveal),
            Normalize(Know, Default.Know),
            Normalize(Vague, Default.Vague),
            Normalize(Forget, Default.Forget),
            Normalize(Exit, Default.Exit),
            Normalize(EnterMaimemo, Default.EnterMaimemo),
            Normalize(Previous, Default.Previous));
    }

    private static string Normalize(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}

public sealed class ShortcutSettingsStore
{
    private readonly string _path;

    public ShortcutSettingsStore()
    {
        _path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DisplayHub",
            "shortcuts.json");
    }

    public ShortcutSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                return (JsonSerializer.Deserialize<ShortcutSettings>(json) ?? ShortcutSettings.Default)
                    .Normalize();
            }
        }
        catch
        {
        }

        return ShortcutSettings.Default;
    }

    public void Save(ShortcutSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(settings.Normalize()));
    }
}
