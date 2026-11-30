using System.IO.Ports;
using System.Text;
using CodexBridge.Services;

namespace CodexBridge.Bridge;

/// <summary>
/// USB CDC/serial transport. The board is normally powered from USB, so this
/// is the most reliable path when Windows BLE is flaky.
/// </summary>
public sealed class SerialDeviceBridge : IAsyncDisposable
{
    private readonly DiagnosticLogger _logger;
    private readonly object _sync = new();
    private SerialPort? _port;
    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private volatile bool _paused;
    private bool _disposed;

    public SerialDeviceBridge(DiagnosticLogger logger)
    {
        _logger = logger;
    }

    public bool IsOpen
    {
        get
        {
            lock (_sync)
            {
                return _port?.IsOpen == true;
            }
        }
    }

    public string? PortName { get; private set; }

    public event EventHandler? Connected;
    public event EventHandler<string>? DeviceSceneChanged;
    public event EventHandler<string>? DeviceKeyEvent;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_loop is not null)
        {
            return Task.CompletedTask;
        }

        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = Task.Run(() => RunAsync(_lifetime.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task<bool> PushJsonAsync(string json, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(json) || _disposed)
        {
            return Task.FromResult(false);
        }

        lock (_sync)
        {
            if (_port?.IsOpen != true)
            {
                return Task.FromResult(false);
            }

            try
            {
                _port.WriteLine(json);
                return Task.FromResult(true);
            }
            catch (Exception exception)
            {
                _logger.Error(
                    "serial_write_failed",
                    new Dictionary<string, string?>
                    {
                        ["exceptionType"] = exception.GetType().Name
                    });
                return Task.FromResult(false);
            }
        }
    }

    public async Task<bool> PushImageAsync(
        byte[] mono,
        string phase,
        string rating,
        int dotX,
        int dotY,
        uint sequence,
        CancellationToken cancellationToken)
    {
        const int chunkSize = 512;
        const int expected = 240 * 240 * 2 / 8;
        if (mono.Length != expected)
        {
            return false;
        }

        var header =
            $"{{\"v\":3,\"op\":\"image\",\"id\":\"maimemo\",\"len\":{expected}," +
            $"\"chunk\":{chunkSize},\"seq\":{sequence},\"phase\":\"{phase}\"," +
            $"\"rating\":\"{rating}\",\"dx\":{dotX},\"dy\":{dotY}}}";
        if (!await PushJsonAsync(header, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var chunks = (mono.Length + chunkSize - 1) / chunkSize;
        for (var index = 0; index < chunks; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offset = index * chunkSize;
            var length = Math.Min(chunkSize, mono.Length - offset);
            var base64 = Convert.ToBase64String(mono, offset, length);
            var line =
                $"{{\"v\":3,\"op\":\"imgdata\",\"idx\":{index},\"data\":\"{base64}\"}}";
            if (!await PushJsonAsync(line, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            // The ESP32 parser needs time to drain each JSON line at 115200
            // baud; 10 ms was too aggressive and could drop image chunks.
            await Task.Delay(6, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    public async Task PauseForFlashAsync()
    {
        _paused = true;
        SerialPort? port;
        lock (_sync)
        {
            port = _port;
            _port = null;
            PortName = null;
        }

        try
        {
            port?.Close();
            port?.Dispose();
        }
        catch
        {
        }

        await Task.Delay(300).ConfigureAwait(false);
    }

    public void ResumeAfterFlash() => _paused = false;

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            if (_paused)
            {
                await Task.Delay(500, token).ConfigureAwait(false);
                continue;
            }

            foreach (var portName in SerialPort.GetPortNames().OrderBy(name => name))
            {
                if (token.IsCancellationRequested || _paused)
                {
                    return;
                }

                if (TryOpen(portName, token))
                {
                    ReadLoop(token);
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private bool TryOpen(string portName, CancellationToken token)
    {
        SerialPort? port = null;
        try
        {
            port = new SerialPort(portName, 921600, Parity.None, 8, StopBits.One)
            {
                DtrEnable = false,
                RtsEnable = false,
                ReadTimeout = 700,
                WriteTimeout = 700,
                NewLine = "\n"
            };
            port.Open();
            port.WriteLine("ping");
            var deadline = DateTime.UtcNow.AddMilliseconds(900);
            while (DateTime.UtcNow < deadline && !token.IsCancellationRequested)
            {
                try
                {
                    var line = port.ReadLine().Trim();
                    if (line.Contains("PONG", StringComparison.OrdinalIgnoreCase))
                    {
                        lock (_sync)
                        {
                            _port = port;
                            PortName = portName;
                        }

                        _logger.Info(
                            "serial_connected",
                            new Dictionary<string, string?> { ["status"] = portName });
                        Connected?.Invoke(this, EventArgs.Empty);
                        return true;
                    }
                }
                catch (TimeoutException)
                {
                    break;
                }
            }

            port.Close();
            port.Dispose();
            return false;
        }
        catch (Exception exception)
        {
            try
            {
                port?.Dispose();
            }
            catch
            {
            }

            _logger.Error(
                "serial_open_failed",
                new Dictionary<string, string?>
                {
                    ["status"] = portName,
                    ["exceptionType"] = exception.GetType().Name
                });
            return false;
        }
    }

    private void ReadLoop(CancellationToken token)
    {
        SerialPort? port;
        lock (_sync)
        {
            port = _port;
        }

        if (port is null)
        {
            return;
        }

        try
        {
            while (!token.IsCancellationRequested && port.IsOpen)
            {
                try
                {
                    var line = port.ReadLine().Trim();
                    HandleLine(line);
                }
                catch (TimeoutException)
                {
                }
            }
        }
        catch (Exception exception)
        {
            _logger.Error(
                "serial_read_failed",
                new Dictionary<string, string?>
                {
                    ["exceptionType"] = exception.GetType().Name
                });
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_port, port))
                {
                    _port = null;
                    PortName = null;
                }
            }

            try
            {
                port.Close();
                port.Dispose();
            }
            catch
            {
            }
        }
    }

    private void HandleLine(string line)
    {
        if (line.StartsWith("IMG_", StringComparison.Ordinal) ||
            line.StartsWith("VERSION ", StringComparison.Ordinal) ||
            line.StartsWith("Scene selected:", StringComparison.Ordinal))
        {
            _logger.Info("serial_debug", new Dictionary<string, string?>
            {
                ["status"] = line
            });
        }

        const string statePrefix = "STATE ";
        if (line.StartsWith(statePrefix, StringComparison.Ordinal))
        {
            var stateJson = line[statePrefix.Length..];
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(stateJson);
                if (document.RootElement.TryGetProperty("id", out var id) &&
                    id.GetString() is { Length: > 0 } scene)
                {
                    DeviceSceneChanged?.Invoke(this, scene);
                }
            }
            catch
            {
            }

            return;
        }

        const string eventPrefix = "EVENT ";
        if (!line.StartsWith(eventPrefix, StringComparison.Ordinal))
        {
            return;
        }

        var eventJson = line[eventPrefix.Length..];
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(eventJson);
            if (document.RootElement.TryGetProperty("key", out var key) &&
                key.GetString() is { Length: > 0 } pressed)
            {
                DeviceKeyEvent?.Invoke(this, pressed);
            }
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
        _lifetime?.Cancel();
        try
        {
            if (_loop is not null)
            {
                await _loop.ConfigureAwait(false);
            }
        }
        catch
        {
        }

        lock (_sync)
        {
            try
            {
                _port?.Close();
                _port?.Dispose();
            }
            catch
            {
            }

            _port = null;
        }

        _lifetime?.Dispose();
    }
}
