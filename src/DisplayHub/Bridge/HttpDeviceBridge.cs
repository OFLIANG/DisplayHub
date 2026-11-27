using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CodexBridge.Models;
using CodexBridge.Services;

namespace CodexBridge.Bridge;

public sealed class HttpDeviceBridge : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly DeviceSettingsStore _settingsStore;
    private readonly DiagnosticLogger _logger;
    private readonly object _sync = new();
    private DeviceSettings _settings;

    public HttpDeviceBridge(
        DeviceSettingsStore settingsStore,
        DiagnosticLogger logger)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(logger);
        _settingsStore = settingsStore;
        _logger = logger;
        _settings = settingsStore.Current;
        _http = new HttpClient { Timeout = DefaultTimeout };
    }

    public DeviceSettings Settings
    {
        get
        {
            lock (_sync)
            {
                return _settings;
            }
        }
    }

    public void ReloadSettings()
    {
        lock (_sync)
        {
            _settings = _settingsStore.Load();
        }
    }

    public async Task<DeviceTestResult> TestAsync(
        string address,
        CancellationToken cancellationToken)
    {
        if (!DeviceAddress.TryNormalize(address, out var normalized, out var error))
        {
            return new DeviceTestResult(false, error);
        }

        try
        {
            using var response = await _http
                .GetAsync($"http://{normalized}/ping", cancellationToken)
                .ConfigureAwait(false);
            var body = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);

            return response.IsSuccessStatusCode
                ? new DeviceTestResult(true, body)
                : new DeviceTestResult(false, $"HTTP {(int)response.StatusCode}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogFailure("device_test_failed", exception);
            return new DeviceTestResult(false, exception.Message);
        }
    }

    public async Task<bool> PushAsync(
        MonitorState state,
        CancellationToken cancellationToken,
        string? addressOverride = null,
        bool force = false)
    {
        var settings = Settings;
        if (!force && !settings.AutoPush)
        {
            return false;
        }

        var address = string.IsNullOrWhiteSpace(addressOverride)
            ? settings.IpAddress
            : addressOverride;

        if (!DeviceAddress.TryNormalize(address, out var normalized, out _))
        {
            if (!string.IsNullOrWhiteSpace(address))
            {
                _logger.Error(
                    "push_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = "invalid_address"
                    });
            }

            return false;
        }

        try
        {
            string path;
            string json;

            if (state.Snapshot is null)
            {
                if (state.Status == MonitorStatus.Starting)
                {
                    return false;
                }

                path = "/api/status";
                json = JsonSerializer.Serialize(
                    QuotaPayloadMapper.MapDeviceStatus(state),
                    JsonOptions);
            }
            else
            {
                path = "/api/usage";
                json = JsonSerializer.Serialize(
                    QuotaPayloadMapper.Map(state.Snapshot, state),
                    JsonOptions);
            }

            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _http
                .PostAsync($"http://{normalized}{path}", content, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _logger.Error(
                    "push_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = $"http_{(int)response.StatusCode}"
                    });
                return false;
            }

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogFailure("push_failed", exception);
            return false;
        }
    }

    public async Task<bool> PushSceneAsync(
        string json,
        CancellationToken cancellationToken)
    {
        var settings = Settings;
        if (!DeviceAddress.TryNormalize(settings.IpAddress, out var normalized, out _))
        {
            return false;
        }

        try
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _http
                .PostAsync($"http://{normalized}/api/scene", content, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _logger.Error(
                    "push_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = $"http_{(int)response.StatusCode}"
                    });
                return false;
            }

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogFailure("push_failed", exception);
            return false;
        }
    }

    private void LogFailure(string eventName, Exception exception) =>
        _logger.Error(
            eventName,
            new Dictionary<string, string?>
            {
                ["exceptionType"] = exception.GetType().Name
            });

    public void Dispose()
    {
        _http.Dispose();
    }
}

public sealed record DeviceTestResult(bool Ok, string Message);
