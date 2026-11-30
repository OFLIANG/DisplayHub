using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CodexBridge.Services;

namespace CodexBridge.Bridge;

public sealed class DeviceSettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly string _filePath;
    private readonly DiagnosticLogger? _logger;
    private readonly object _sync = new();
    private DeviceSettings _cached;

    public DeviceSettingsStore(string? filePath = null, DiagnosticLogger? logger = null)
    {
        var directory = filePath is null
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CodexBridge")
            : Path.GetDirectoryName(filePath) ?? string.Empty;
        Directory.CreateDirectory(directory);
        _filePath = filePath ?? Path.Combine(directory, "settings.json");
        _logger = logger;
        _cached = LoadCore();
    }

    public DeviceSettings Current
    {
        get
        {
            lock (_sync)
            {
                return _cached;
            }
        }
    }

    public DeviceSettings Load()
    {
        lock (_sync)
        {
            _cached = LoadCore();
            return _cached;
        }
    }

    public void Save(DeviceSettings settings)
    {
        lock (_sync)
        {
            var json = JsonSerializer.Serialize(settings, Options);
            var tempPath = _filePath + ".tmp";

            try
            {
                File.WriteAllText(tempPath, json);
                // A crash can leave a half-written temp file, but never a
                // half-written settings.json: the replace is atomic on NTFS.
                File.Move(tempPath, _filePath, overwrite: true);
                _cached = settings;
            }
            finally
            {
                TryDelete(tempPath);
            }
        }
    }

    private DeviceSettings LoadCore()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return DeviceSettings.Default;
            }

            var json = File.ReadAllText(_filePath);
            var node = JsonNode.Parse(json);
            if (node is not JsonObject obj)
            {
                ReportInvalid(null, "invalid_shape");
                return DeviceSettings.Default;
            }

            var ip = obj["ipAddress"]?.GetValue<string>() ?? string.Empty;
            var autoPush = obj["autoPush"]?.GetValue<bool>() ?? true;
            var transport = ParseTransport(obj["transport"]);
            var rotation = Math.Clamp(obj["rotation"]?.GetValue<int>() ?? 3, 0, 3);
            var mirrorX = obj["mirrorX"]?.GetValue<bool>() ?? false;
            var mirrorY = obj["mirrorY"]?.GetValue<bool>() ?? false;
            var theme = obj["theme"]?.GetValue<string>() == "black" ? "black" : "light";
            var clockMode = obj["clockMode"]?.GetValue<string>() switch
            {
                "flip" => "flip",
                "analog" => "analog",
                _ => "tech"
            };
            var maimemoMuted = obj["maimemoMuted"]?.GetValue<bool>() ?? true;

            return new DeviceSettings(ip, autoPush, transport, rotation, mirrorX, mirrorY, theme, clockMode, maimemoMuted);
        }
        catch (Exception exception)
        {
            ReportInvalid(exception, "parse_failed");
            return DeviceSettings.Default;
        }
    }

    private void ReportInvalid(Exception? exception, string status)
    {
        try
        {
            if (File.Exists(_filePath))
            {
                File.Copy(_filePath, _filePath + ".corrupt", overwrite: true);
            }
        }
        catch
        {
            // Best effort: the diagnostic log matters more than the backup.
        }

        try
        {
            _logger?.Error(
                "settings_invalid",
                new Dictionary<string, string?>
                {
                    ["status"] = status,
                    ["exceptionType"] = exception?.GetType().Name
                });
        }
        catch
        {
            // A logging failure must never make settings unreadable.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static TransportMode ParseTransport(JsonNode? token)
    {
        if (token is not JsonValue value)
        {
            return TransportMode.HttpAndBle;
        }

        if (value.GetValueKind() == JsonValueKind.String &&
            value.TryGetValue<string>(out var text) &&
            Enum.TryParse<TransportMode>(text, true, out var named) &&
            Enum.IsDefined(named))
        {
            return named;
        }

        if (value.GetValueKind() == JsonValueKind.Number &&
            value.TryGetValue<int>(out var number) &&
            Enum.IsDefined(typeof(TransportMode), number))
        {
            return (TransportMode)number;
        }

        return TransportMode.HttpAndBle;
    }
}
