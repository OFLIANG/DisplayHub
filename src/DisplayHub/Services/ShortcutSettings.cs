using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CodexBridge.Services;

public sealed record ShortcutSettings(
    string Reveal = "Ctrl+Alt+Space",
    string Know = "Ctrl+Alt+Q",
    string Vague = "Ctrl+Alt+W",
    string Forget = "Ctrl+Alt+E",
    string Exit = "Ctrl+Alt+X",
    string EnterMaimemo = "Ctrl+Alt+O",
    string Previous = "Ctrl+Alt+Z",
    string Familiar = "Ctrl+Alt+F")
{
    public static ShortcutSettings Default { get; } = new();

    public ShortcutSettings Normalize()
    {
        return new ShortcutSettings(
            Normalize(Reveal),
            Normalize(Know),
            Normalize(Vague),
            Normalize(Forget),
            Normalize(Exit),
            Normalize(EnterMaimemo),
            Normalize(Previous),
            Normalize(Familiar));
    }

    private static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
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
                var hasPrevious = JsonNode.Parse(json)?["Previous"] is not null;
                var hasFamiliar = JsonNode.Parse(json)?["Familiar"] is not null;
                var hasEnter = JsonNode.Parse(json)?["EnterMaimemo"] is not null;
                var settings = (JsonSerializer.Deserialize<ShortcutSettings>(json) ??
                                ShortcutSettings.Default).Normalize();
                var changed = false;
                if (!hasPrevious)
                {
                    // Configs written before the previous-word shortcut existed
                    // get the default once; later an explicit empty value is kept.
                    settings = settings with { Previous = ShortcutSettings.Default.Previous };
                    changed = true;
                }

                if (!hasFamiliar)
                {
                    settings = settings with { Familiar = ShortcutSettings.Default.Familiar };
                    changed = true;
                }

                if (!hasEnter ||
                    string.IsNullOrWhiteSpace(settings.EnterMaimemo) ||
                    string.Equals(settings.EnterMaimemo, "Ctrl+M", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(settings.EnterMaimemo, "Ctrl+Alt+M", StringComparison.OrdinalIgnoreCase))
                {
                    // Ctrl+M is commonly claimed by other applications, and
                    // Ctrl+Alt+M is the default for the reveal action here.
                    // Use a dedicated, non-conflicting toggle by default.
                    settings = settings with { EnterMaimemo = ShortcutSettings.Default.EnterMaimemo };
                    changed = true;
                }

                if (changed)
                {
                    Save(settings);
                }

                return settings;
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
