using System.Text;
using CodexBridge.Bridge;
using CodexBridge.Scenes;
using CodexBridge.Services;

namespace CodexBridge.Scenes;

/// <summary>
/// Keeps the device cache in sync: every scene update is written to the device,
/// and switching sends a tiny select packet. The device can also cycle its
/// cached scenes with the BOOT button without involving the PC.
/// </summary>
public sealed class ScenePusher : IAsyncDisposable
{
    private readonly SceneStore _scenes;
    private readonly DeviceSettingsStore _settings;
    private readonly HttpDeviceBridge _http;
    private readonly BleDeviceBridge _ble;
    private readonly SerialDeviceBridge? _serial;
    private readonly DiagnosticLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _heartbeat;
    private Task? _heartbeatTask;
    private int _heartbeatTicks;
    private bool _disposed;

    public ScenePusher(
        SceneStore scenes,
        DeviceSettingsStore settings,
        HttpDeviceBridge http,
        BleDeviceBridge ble,
        DiagnosticLogger logger,
        SerialDeviceBridge? serial = null)
    {
        _scenes = scenes;
        _settings = settings;
        _http = http;
        _ble = ble;
        _serial = serial;
        _logger = logger;

        _scenes.SceneUpdated += OnSceneUpdated;
        _scenes.ActiveChanged += OnActiveChanged;
        _scenes.DeviceActiveChanged += OnDeviceActiveChanged;
        _ble.ConnectionChanged += OnBleConnectionChanged;
        if (_serial is not null)
        {
            _serial.Connected += OnSerialConnected;
        }
    }

    public async Task PushAllAsync(CancellationToken cancellationToken)
    {
        foreach (var scene in _scenes.All)
        {
            await PushSceneAsync(scene, cancellationToken).ConfigureAwait(false);
        }

        await PushDisplayAsync(_settings.Current, cancellationToken).ConfigureAwait(false);
        await PushThemeAsync(_settings.Current, cancellationToken).ConfigureAwait(false);
    }

    public Task SelectSceneAsync(string id, CancellationToken cancellationToken) =>
        SendAsync(ScenePacket.SelectJson(id), cancellationToken);

    public async Task PushThemeAsync(DeviceSettings settings, CancellationToken cancellationToken)
    {
        var theme = string.Equals(settings.Theme, "black", StringComparison.OrdinalIgnoreCase)
            ? "black"
            : "light";
        var json = $"{{\"v\":2,\"op\":\"theme\",\"theme\":\"{theme}\"}}";
        await SendAsync(json, cancellationToken).ConfigureAwait(false);
        _logger.Info(
            "theme_changed",
            new Dictionary<string, string?> { ["status"] = theme });
    }

    public async Task PushDisplayAsync(DeviceSettings settings, CancellationToken cancellationToken)
    {
        var json =
            $"{{\"v\":2,\"op\":\"display\",\"rot\":{settings.Rotation}," +
            $"\"mx\":{(settings.MirrorX ? 1 : 0)},\"my\":{(settings.MirrorY ? 1 : 0)}}}";
        await SendAsync(json, cancellationToken).ConfigureAwait(false);
        _logger.Info(
            "display_changed",
            new Dictionary<string, string?>
            {
                ["status"] = $"{settings.Rotation}/{settings.MirrorX}/{settings.MirrorY}"
            });
    }

    public async Task PushActiveAsync(CancellationToken cancellationToken)
    {
        var scene = _scenes.Get(_scenes.ActiveId);
        if (scene is not null)
        {
            await PushSceneAsync(scene, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Refreshes the device cache every 15 seconds. Every fourth tick also
    /// refreshes the three inactive scenes, so BOOT switching still has fresh
    /// data without sending four packets every second.
    /// </summary>
    public void StartHeartbeat()
    {
        if (_heartbeat is not null || _disposed)
        {
            return;
        }

        _heartbeat = new CancellationTokenSource();
        _heartbeatTask = Task.Run(() => HeartbeatAsync(_heartbeat.Token));
    }

    private async Task HeartbeatAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                _heartbeatTicks++;
                if (_heartbeatTicks % 4 == 0)
                {
                    await PushAllScenesAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var scene = _scenes.Get(_scenes.ActiveId);
                if (scene is not null)
                {
                    await PushSceneAsync(scene, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    private async Task PushAllScenesAsync(CancellationToken cancellationToken)
    {
        foreach (var scene in _scenes.All)
        {
            await PushSceneAsync(scene, cancellationToken).ConfigureAwait(false);
        }
    }

    private void OnSceneUpdated(object? sender, ScenePacket scene)
    {
        // Inactive scenes stay in the PC cache. Sending every provider tick
        // would write clock/system packets to the device even while another
        // scene is visible, wasting USB/BLE bandwidth and CPU.
        if (!string.Equals(scene.Id, _scenes.ActiveId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = PushSceneSafeAsync(scene);
    }

    private void OnActiveChanged(object? sender, string id) =>
        _ = PushSelectionAndActiveAsync(id);

    private void OnDeviceActiveChanged(object? sender, string id) =>
        _ = PushActiveSafeAsync();

    private async Task PushSelectionAndActiveAsync(string id)
    {
        try
        {
            await PushSelectAsync(id, CancellationToken.None).ConfigureAwait(false);
            await PushActiveAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    private void OnBleConnectionChanged(object? sender, BleConnectionState state)
    {
        if (state == BleConnectionState.Connected)
        {
            _ = PushAllSafeAsync();
            _ = PushSelectSafeAsync(_scenes.ActiveId);
        }
    }

    private void OnSerialConnected(object? sender, EventArgs e)
    {
        _ = PushAllSafeAsync();
        _ = PushSelectSafeAsync(_scenes.ActiveId);
    }

    private async Task PushActiveSafeAsync()
    {
        try
        {
            await PushActiveAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    private async Task PushSceneSafeAsync(ScenePacket scene)
    {
        try
        {
            if (!string.Equals(scene.Id, _scenes.ActiveId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await PushSceneAsync(scene, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    private async Task PushSelectSafeAsync(string id)
    {
        try
        {
            await PushSelectAsync(id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    private async Task PushAllSafeAsync()
    {
        try
        {
            await PushAllAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }
    private async Task PushSceneAsync(ScenePacket scene, CancellationToken cancellationToken)
    {
        var json = scene.ToJson();
        var byteCount = Encoding.UTF8.GetByteCount(json);
        if (byteCount > 125)
        {
            _logger.Error(
                "scene_push_failed",
                new Dictionary<string, string?>
                {
                    ["status"] = "payload_too_large",
                    ["errorCode"] = byteCount.ToString()
                });
            return;
        }

        await SendAsync(json, cancellationToken).ConfigureAwait(false);
    }

    private async Task PushSelectAsync(string id, CancellationToken cancellationToken)
    {
        var json = ScenePacket.SelectJson(id);
        await SendAsync(json, cancellationToken).ConfigureAwait(false);
        _logger.Info(
            "scene_changed",
            new Dictionary<string, string?> { ["status"] = id });
    }

    private async Task SendAsync(string json, CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var transport = _settings.Current.Transport;
            var serialAllowed = transport is TransportMode.HttpAndBle or TransportMode.SerialOnly;
            var httpAllowed = transport is TransportMode.HttpAndBle or TransportMode.HttpOnly;
            var bleAllowed = transport is TransportMode.HttpAndBle or TransportMode.BleOnly;

            if (serialAllowed &&
                _serial?.IsOpen == true &&
                await _serial.PushJsonAsync(json, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            if (httpAllowed)
            {
                await _http.PushSceneAsync(json, cancellationToken).ConfigureAwait(false);
            }

            if (bleAllowed)
            {
                await _ble.PushJsonAsync(json, cancellationToken).ConfigureAwait(false);

                // NimBLE on the ESP32 needs a short gap between notifications;
                // writing four packets back-to-back can exhaust its buffers.
                await Task.Delay(400, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void LogFailure(Exception exception)
    {
        try
        {
            _logger.Error(
                "scene_push_failed",
                new Dictionary<string, string?>
                {
                    ["exceptionType"] = exception.GetType().Name
                });
        }
        catch
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _scenes.SceneUpdated -= OnSceneUpdated;
        _scenes.ActiveChanged -= OnActiveChanged;
        _scenes.DeviceActiveChanged -= OnDeviceActiveChanged;
        _ble.ConnectionChanged -= OnBleConnectionChanged;
        if (_serial is not null)
        {
            _serial.Connected -= OnSerialConnected;
        }

        if (_heartbeat is not null)
        {
            _heartbeat.Cancel();
            try
            {
                if (_heartbeatTask is not null)
                {
                    await _heartbeatTask.ConfigureAwait(false);
                }
            }
            catch
            {
            }

            _heartbeat.Dispose();
            _heartbeat = null;
        }

        _gate.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }
}
