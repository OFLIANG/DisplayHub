using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using CodexBridge.Models;
using CodexBridge.Services;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace CodexBridge.Bridge;

public enum BleConnectionState
{
    Idle,
    Scanning,
    Connecting,
    Connected,
    Disconnected,
    NotFound,
    ConnectFailed,
    Error
}

public sealed class BleDeviceBridge : IAsyncDisposable
{
    private static readonly string[] SupportedDeviceNames = ["DisplayHub", "EchoMelonCod", "CodexBridge"];
    private const int MaximumPayloadBytes = 125; // ESP32 requests an ATT MTU of 128.
    private static readonly Guid ServiceUuid = Guid.Parse("6f4d0001-9c8f-4c2a-9f12-000000000001");
    private static readonly Guid UsageCharacteristicUuid = Guid.Parse("6f4d0002-9c8f-4c2a-9f12-000000000002");
    private static readonly Guid StateCharacteristicUuid = Guid.Parse("6f4d0003-9c8f-4c2a-9f12-000000000003");
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly DiagnosticLogger _logger;
    private readonly DeviceSettingsStore _settingsStore;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly object _sync = new();
    private BluetoothLEAdvertisementWatcher? _watcher;
    private BluetoothLEDevice? _device;
    private GattDeviceService? _service;
    private GattCharacteristic? _characteristic;
    private GattCharacteristic? _stateCharacteristic;
    private Task? _loopTask;
    private CancellationTokenSource? _loopCts;
    private CancellationTokenSource? _disconnectCts;
    private BleConnectionState _state = BleConnectionState.Idle;
    private ulong _bluetoothAddress;
    private bool _disposed;

    public BleDeviceBridge(DeviceSettingsStore settingsStore, DiagnosticLogger logger)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(logger);
        _settingsStore = settingsStore;
        _logger = logger;
    }

    public BleConnectionState State
    {
        get
        {
            lock (_sync)
            {
                return _state;
            }
        }
    }

    public event EventHandler<BleConnectionState>? ConnectionChanged;
    public event EventHandler<string>? DeviceSceneChanged;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_loopTask is not null)
        {
            return Task.CompletedTask;
        }

        _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loopTask = Task.Run(() => RunAsync(_loopCts.Token), _loopCts.Token);
        return Task.CompletedTask;
    }

    public async Task<bool> PushAsync(
        MonitorState state,
        CancellationToken cancellationToken,
        bool force = false)
    {
        if (_disposed)
        {
            return false;
        }

        if (!force && !_settingsStore.Current.AutoPush)
        {
            return false;
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            GattCharacteristic? characteristic;
            lock (_sync)
            {
                characteristic = _characteristic;
            }

            if (characteristic is null)
            {
                return false;
            }

            string json;
            if (state.Snapshot is null)
            {
                if (state.Status == MonitorStatus.Starting)
                {
                    return false;
                }

                json = JsonSerializer.Serialize(
                    QuotaPayloadMapper.MapBleStatus(state),
                    JsonOptions);
            }
            else
            {
                json = JsonSerializer.Serialize(
                    QuotaPayloadMapper.MapBle(state.Snapshot, state),
                    JsonOptions);
            }

            var byteCount = Encoding.UTF8.GetByteCount(json);
            if (byteCount > MaximumPayloadBytes)
            {
                _logger.Error(
                    "ble_write_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = "payload_too_large",
                        ["errorCode"] = byteCount.ToString()
                    });
                return false;
            }

            using var writer = new DataWriter();
            writer.UnicodeEncoding = Windows.Storage.Streams.UnicodeEncoding.Utf8;
            writer.WriteString(json);
            var buffer = writer.DetachBuffer();

            var result = await characteristic
                .WriteValueAsync(buffer, GattWriteOption.WriteWithResponse)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);

            if (result != GattCommunicationStatus.Success)
            {
                _logger.Error(
                    "ble_write_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = result.ToString().ToLowerInvariant()
                    });
                ForceDisconnect();
                return false;
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.Error(
                "ble_write_failed",
                new Dictionary<string, string?> { ["exceptionType"] = exception.GetType().Name });
            ForceDisconnect();
            return false;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<bool> PushJsonAsync(
        string json,
        CancellationToken cancellationToken)
    {
        if (_disposed || string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            GattCharacteristic? characteristic;
            lock (_sync)
            {
                characteristic = _characteristic;
            }

            if (characteristic is null)
            {
                return false;
            }

            var byteCount = Encoding.UTF8.GetByteCount(json);
            if (byteCount > MaximumPayloadBytes)
            {
                _logger.Error(
                    "ble_write_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = "payload_too_large",
                        ["errorCode"] = byteCount.ToString()
                    });
                return false;
            }

            using var writer = new DataWriter();
            writer.UnicodeEncoding = Windows.Storage.Streams.UnicodeEncoding.Utf8;
            writer.WriteString(json);
            var buffer = writer.DetachBuffer();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);

            GattCommunicationStatus result;
            try
            {
                result = await characteristic
                    .WriteValueAsync(buffer, GattWriteOption.WriteWithoutResponse)
                    .AsTask(linked.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.Error(
                    "ble_write_failed",
                    new Dictionary<string, string?> { ["status"] = "timeout" });
                ForceDisconnect();
                return false;
            }

            if (result != GattCommunicationStatus.Success)
            {
                _logger.Error(
                    "ble_write_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = result.ToString().ToLowerInvariant()
                    });
                ForceDisconnect();
                return false;
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.Error(
                "ble_write_failed",
                new Dictionary<string, string?> { ["exceptionType"] = exception.GetType().Name });
            ForceDisconnect();
            return false;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var found = await ScanForDeviceAsync(token).ConfigureAwait(false);
                if (!found)
                {
                    SetState(BleConnectionState.NotFound);
                    await DelayAsync(ReconnectDelay, token).ConfigureAwait(false);
                    continue;
                }

                SetState(BleConnectionState.Connecting);
                var connected = await ConnectAsync(token).ConfigureAwait(false);
                if (!connected)
                {
                    SetState(BleConnectionState.ConnectFailed);
                    await CleanupAsync().ConfigureAwait(false);
                    await DelayAsync(ReconnectDelay, token).ConfigureAwait(false);
                    continue;
                }

                SetState(BleConnectionState.Connected);
                await WaitForDisconnectAsync(token).ConfigureAwait(false);
                SetState(BleConnectionState.Disconnected);
                await CleanupAsync().ConfigureAwait(false);
                await DelayAsync(ReconnectDelay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                SetState(BleConnectionState.Error);
                await CleanupAsync().ConfigureAwait(false);
                await DelayAsync(ReconnectDelay, token).ConfigureAwait(false);
            }
        }

        await CleanupAsync().ConfigureAwait(false);
    }

    private async Task<bool> ScanForDeviceAsync(CancellationToken token)
    {
        var tcs = new TaskCompletionSource<ulong>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelRegistration = token.Register(() => tcs.TrySetCanceled());

        _watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Active
        };

        void Received(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            var name = args.Advertisement.LocalName ?? string.Empty;
            var hasService = args.Advertisement.ServiceUuids.Contains(ServiceUuid);
            if (string.IsNullOrEmpty(name) && !hasService)
            {
                return;
            }

            if (!hasService &&
                !SupportedDeviceNames.Any(deviceName =>
                    name.Contains(deviceName, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            tcs.TrySetResult(args.BluetoothAddress);
        }

        _watcher.Received += Received;

        try
        {
            SetState(BleConnectionState.Scanning);
            _watcher.Start();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(ScanTimeout);
            using var timeoutRegistration = timeoutCts.Token.Register(() => tcs.TrySetCanceled());

            _bluetoothAddress = await tcs.Task.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            _watcher.Received -= Received;
            try
            {
                _watcher.Stop();
            }
            catch
            {
            }
            _watcher = null;
        }
    }

    private async Task<bool> ConnectAsync(CancellationToken token)
    {
        _device = await BluetoothLEDevice
            .FromBluetoothAddressAsync(_bluetoothAddress)
            .AsTask(token)
            .ConfigureAwait(false);

        if (_device is null)
        {
            return false;
        }

        _device.ConnectionStatusChanged += OnConnectionStatusChanged;

        var servicesResult = await _device
            .GetGattServicesAsync(BluetoothCacheMode.Uncached)
            .AsTask(token)
            .ConfigureAwait(false);

        if (servicesResult.Status != GattCommunicationStatus.Success)
        {
            return false;
        }

        _service = servicesResult.Services.FirstOrDefault(s => s.Uuid == ServiceUuid);
        if (_service is null)
        {
            return false;
        }

        var characteristicsResult = await _service
            .GetCharacteristicsAsync(BluetoothCacheMode.Uncached)
            .AsTask(token)
            .ConfigureAwait(false);

        if (characteristicsResult.Status != GattCommunicationStatus.Success)
        {
            return false;
        }

        _characteristic = characteristicsResult.Characteristics.FirstOrDefault(c => c.Uuid == UsageCharacteristicUuid);
        _stateCharacteristic = characteristicsResult.Characteristics.FirstOrDefault(c => c.Uuid == StateCharacteristicUuid);

        if (_stateCharacteristic is not null)
        {
            try
            {
                await _stateCharacteristic
                    .WriteClientCharacteristicConfigurationDescriptorAsync(
                        GattClientCharacteristicConfigurationDescriptorValue.Notify)
                    .AsTask(token)
                    .ConfigureAwait(false);
                _stateCharacteristic.ValueChanged += OnStateValueChanged;

                var read = await _stateCharacteristic
                    .ReadValueAsync(BluetoothCacheMode.Uncached)
                    .AsTask(token)
                    .ConfigureAwait(false);
                if (read.Status == GattCommunicationStatus.Success)
                {
                    ApplyStateJson(read.Value);
                }
            }
            catch (Exception exception) when (
                exception is not OperationCanceledException)
            {
                _logger.Error(
                    "ble_state_subscribe_failed",
                    new Dictionary<string, string?>
                    {
                        ["exceptionType"] = exception.GetType().Name
                    });
            }
        }

        return _characteristic is not null;
    }

    private void OnStateValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        try
        {
            ApplyStateJson(args.CharacteristicValue);
        }
        catch
        {
        }
    }

    private void ApplyStateJson(IBuffer buffer)
    {
        if (buffer is null)
        {
            return;
        }

        using var reader = DataReader.FromBuffer(buffer);
        var json = reader.ReadString(reader.UnconsumedBufferLength);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("id", out var idValue))
        {
            return;
        }

        var id = idValue.GetString();
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        DeviceSceneChanged?.Invoke(this, id);
    }

    private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
    {
        // 断开由 WaitForDisconnectAsync 监听，此处仅作占位
    }

    private async Task WaitForDisconnectAsync(CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        lock (_sync)
        {
            _disconnectCts = linked;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = linked.Token.Register(() => tcs.TrySetResult(false));

        void Handler(BluetoothLEDevice sender, object args)
        {
            if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
            {
                tcs.TrySetResult(true);
            }
        }

        if (_device is not null)
        {
            _device.ConnectionStatusChanged += Handler;
        }

        try
        {
            await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            if (_device is not null)
            {
                _device.ConnectionStatusChanged -= Handler;
            }
            lock (_sync)
            {
                _disconnectCts = null;
            }
        }
    }

    private void ForceDisconnect()
    {
        lock (_sync)
        {
            if (_stateCharacteristic is not null)
            {
                try { _stateCharacteristic.ValueChanged -= OnStateValueChanged; } catch { }
                _stateCharacteristic = null;
            }

            _characteristic = null;
            try
            {
                _disconnectCts?.Cancel();
            }
            catch
            {
            }
        }
    }

    private Task CleanupAsync()
    {
        GattCharacteristic? characteristic;
        GattCharacteristic? stateCharacteristic;
        GattDeviceService? service;
        BluetoothLEDevice? device;

        lock (_sync)
        {
            characteristic = _characteristic;
            stateCharacteristic = _stateCharacteristic;
            service = _service;
            device = _device;
            _characteristic = null;
            _stateCharacteristic = null;
            _service = null;
            _device = null;
        }

        if (stateCharacteristic is not null)
        {
            try { stateCharacteristic.ValueChanged -= OnStateValueChanged; } catch { }
        }

        // GattCharacteristic 不实现 IClosable，无需释放
        if (service is not null)
        {
            try { service.Dispose(); } catch { }
        }

        if (device is not null)
        {
            try { device.ConnectionStatusChanged -= OnConnectionStatusChanged; } catch { }
            try { device.Dispose(); } catch { }
        }

        return Task.CompletedTask;
    }

    private void SetState(BleConnectionState state)
    {
        EventHandler<BleConnectionState>? handler;
        lock (_sync)
        {
            if (_state == state)
            {
                return;
            }

            _state = state;
            handler = ConnectionChanged;
        }

        _logger.Info(
            "ble_connection_changed",
            new Dictionary<string, string?> { ["status"] = state.ToString().ToLowerInvariant() });
        handler?.Invoke(this, state);
    }

    private static async Task DelayAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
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

        if (_loopCts is not null)
        {
            try { _loopCts.Cancel(); } catch { }
            if (_loopTask is not null)
            {
                try { await _loopTask.ConfigureAwait(false); } catch { }
            }
            _loopCts.Dispose();
        }

        await CleanupAsync().ConfigureAwait(false);
    }
}
