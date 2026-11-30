using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace CodexBridge.Services;

public sealed class DiagnosticLogger : IDisposable
{
    private static readonly ConcurrentDictionary<string, object> DirectoryLocks =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> AllowedEvents = new(StringComparer.Ordinal)
    {
        "settings_invalid",
        "rpc_invalid_json",
        "codex_not_found",
        "codex_signed_out",
        "quota_refresh_failed",
        "app_server_stderr",
        "app_started",
        "app_stopped",
        "lifecycle_enabled",
        "lifecycle_disabled",
        "startup_registration_failed",
        "watcher_start_failed",
        "monitor_ipc_failed",
        "ble_connection_changed",
        "ble_write_failed",
        "ble_state_subscribe_failed",
        "serial_connected",
        "serial_open_failed",
        "serial_read_failed",
        "serial_write_failed",
        "push_failed",
        "follow_shutdown_requested",
        "monitor_session_suppressed",
        "ipc_invalid_message",
        "quota_refresh_succeeded",
        "device_test_failed",
        "unhandled_exception",
        "event_handler_failed",
        "shutdown_timeout",
        "shutdown_step_failed",
        "codex_start_timeout",
        "scene_push_failed",
        "scene_changed",
        "display_changed",
        "theme_changed",
        "hotkey_failed",
        "web_server_failed",
        "maimemo_web_started",
        "maimemo_login_detected",
        "maimemo_navigation",
        "maimemo_web_failed",
        "maimemo_web_stopped",
        "maimemo_manual_opened",
        "maimemo_manual_closed",
        "serial_debug",
        "module_failed",
        "shortcut_pressed",
        "shortcut_failed",
        "shortcut_ignored",
        "shortcut_state"
    };

    private static readonly HashSet<string> AllowedFields = new(StringComparer.Ordinal)
    {
        "codexVersion",
        "status",
        "errorCode",
        "exceptionType",
        "fieldPath"
    };

    private readonly string _logDirectory;
    private readonly string _activePath;
    private readonly long _rotationThresholdBytes;
    private readonly int _retainedArchives;
    private readonly TimeProvider _timeProvider;
    private readonly object _sync;
    private bool _disposed;

    public DiagnosticLogger(
        string? logDirectory = null,
        long rotationThresholdBytes = 1_048_576,
        int retainedArchives = 3,
        TimeProvider? timeProvider = null)
    {
        if (rotationThresholdBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rotationThresholdBytes));
        }

        if (retainedArchives < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(retainedArchives));
        }

        var configuredDirectory = logDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CodexBridge",
            "logs");
        _logDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configuredDirectory));
        _activePath = Path.Combine(_logDirectory, "monitor.log");
        _rotationThresholdBytes = rotationThresholdBytes;
        _retainedArchives = retainedArchives;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sync = DirectoryLocks.GetOrAdd(_logDirectory, static _ => new object());
    }

    public void Info(string eventName, IReadOnlyDictionary<string, string?>? fields = null) =>
        Write("Info", eventName, fields);

    public void Error(string eventName, IReadOnlyDictionary<string, string?>? fields = null) =>
        Write("Error", eventName, fields);

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
        }
    }

    private void Write(
        string level,
        string eventName,
        IReadOnlyDictionary<string, string?>? fields)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var sanitizedEvent = SanitizeEventName(eventName);

            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString(
                    "timestamp",
                    _timeProvider.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteString("level", level);
                writer.WriteString("event", sanitizedEvent);
                if (fields is not null)
                {
                    var redactedField = 0;
                    foreach (var field in fields)
                    {
                        if (!AllowedFields.Contains(field.Key))
                        {
                            redactedField++;
                            writer.WriteString($"redactedField{redactedField}", "[REDACTED]");
                            continue;
                        }

                        var sanitizedValue = SanitizeFieldValue(field.Value);
                        if (sanitizedValue is null)
                        {
                            writer.WriteNull(field.Key);
                        }
                        else
                        {
                            writer.WriteString(field.Key, sanitizedValue);
                        }
                    }
                }
                writer.WriteEndObject();
            }

            var json = buffer.ToArray();
            var line = new byte[json.Length + 1];
            json.CopyTo(line, 0);
            line[^1] = (byte)'\n';

            Directory.CreateDirectory(_logDirectory);
            PruneArchives();
            RotateIfNeeded(line.Length);
            using var stream = new FileStream(
                _activePath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read);
            stream.Write(line);
        }
    }

    private void RotateIfNeeded(int pendingBytes)
    {
        if (!File.Exists(_activePath) || new FileInfo(_activePath).Length + pendingBytes <= _rotationThresholdBytes)
        {
            return;
        }

        if (_retainedArchives == 0)
        {
            File.Delete(_activePath);
            return;
        }

        File.Delete(ArchivePath(_retainedArchives));
        for (var archive = _retainedArchives - 1; archive >= 1; archive--)
        {
            var source = ArchivePath(archive);
            if (File.Exists(source))
            {
                File.Move(source, ArchivePath(archive + 1), overwrite: true);
            }
        }

        File.Move(_activePath, ArchivePath(1), overwrite: true);
    }

    private string ArchivePath(int archive) =>
        Path.Combine(_logDirectory, $"monitor.{archive}.log");

    private void PruneArchives()
    {
        foreach (var path in Directory.EnumerateFiles(_logDirectory, "monitor.*.log"))
        {
            var fileName = Path.GetFileName(path);
            const string prefix = "monitor.";
            const string suffix = ".log";
            var number = fileName[prefix.Length..^suffix.Length];
            if (long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var archive) &&
                archive > _retainedArchives)
            {
                File.Delete(path);
            }
        }
    }

    private static string SanitizeEventName(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName))
        {
            throw new ArgumentException("Event name must be non-empty.", nameof(eventName));
        }

        return AllowedEvents.Contains(eventName) ? eventName : "unknown_event";
    }

    private static string? SanitizeFieldValue(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var sanitized = ReplaceLineBreaks(value);
        return sanitized.Length <= 512 ? sanitized : sanitized[..512];
    }

    private static string ReplaceLineBreaks(string value) =>
        value.Replace('\r', ' ').Replace('\n', ' ');
}
