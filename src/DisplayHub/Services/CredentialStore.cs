using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeepSeekCost;

namespace CodexBridge.Services;

/// <summary>
/// Per-user credentials. Nothing is bundled with the app: each installation
/// must provide its own DeepSeek key or explicitly opt into a legacy source.
/// </summary>
public sealed class CredentialStore
{
    private const string FileName = "credentials.json";
    private readonly string _filePath;
    private readonly object _sync = new();
    private string _deepSeekSource = "none";
    private string? _deepSeekKeyProtected;

    public CredentialStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DisplayHub",
            FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        Load();
    }

    public string DeepSeekSource
    {
        get
        {
            lock (_sync)
            {
                return _deepSeekSource;
            }
        }
    }

    public bool HasDeepSeekKey => !string.IsNullOrWhiteSpace(GetDeepSeekApiKey());

    public string? GetDeepSeekApiKey()
    {
        lock (_sync)
        {
            return _deepSeekSource switch
            {
                "apiKey" => Unprotect(_deepSeekKeyProtected),
                "environment" => Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY"),
                "legacy" => ReadLegacyDeepSeekKey(),
                _ => null
            };
        }
    }

    public void SaveDeepSeek(string source, string? newKey)
    {
        lock (_sync)
        {
            _deepSeekSource = source is "apiKey" or "environment" or "legacy" or "none"
                ? source
                : "none";

            if (_deepSeekSource == "apiKey" && newKey is not null)
            {
                _deepSeekKeyProtected = string.IsNullOrWhiteSpace(newKey)
                    ? null
                    : Dpapi.Protect(newKey.Trim());
            }

            if (_deepSeekSource != "apiKey")
            {
                _deepSeekKeyProtected = null;
            }

            SaveCore();
        }
    }

    public void ClearDeepSeek()
    {
        lock (_sync)
        {
            _deepSeekSource = "none";
            _deepSeekKeyProtected = null;
            SaveCore();
        }
    }

    private static string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            var value = Dpapi.Unprotect(protectedValue);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadLegacyDeepSeekKey()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DeepSeekCost",
                "settings.json");
            if (!File.Exists(path))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.TryGetProperty("apiKeyProtected", out var value) &&
                value.ValueKind == JsonValueKind.String)
            {
                return Unprotect(value.GetString());
            }
        }
        catch
        {
        }

        return null;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var node = JsonNode.Parse(File.ReadAllText(_filePath));
            if (node is not JsonObject obj)
            {
                return;
            }

            _deepSeekSource = obj["deepSeekSource"]?.GetValue<string>() ?? "none";
            _deepSeekKeyProtected = obj["deepSeekKeyProtected"]?.GetValue<string>();
        }
        catch
        {
        }
    }

    private void SaveCore()
    {
        var obj = new JsonObject
        {
            ["deepSeekSource"] = _deepSeekSource,
            ["deepSeekKeyProtected"] = _deepSeekKeyProtected
        };
        var temp = _filePath + ".tmp";
        File.WriteAllText(temp, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _filePath, overwrite: true);
    }
}
