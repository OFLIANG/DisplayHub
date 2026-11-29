using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using CodexBridge.Scenes;
using CodexBridge.Services;

namespace CodexBridge.Providers;

public sealed class SystemSceneProvider : IAsyncDisposable
{
    private readonly SceneStore _scenes;
    private readonly DiagnosticLogger _logger;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;
    private ulong _lastIdle;
    private ulong _lastKernel;
    private ulong _lastUser;
    private long _lastNetworkBytes;
    private DateTimeOffset _lastNetworkAt;
    private NetworkInterface[] _networkInterfaces = [];
    private DateTimeOffset _networkInterfacesAt;
    private bool _disposed;

    public SystemSceneProvider(SceneStore scenes, DiagnosticLogger logger)
    {
        _scenes = scenes;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Update();
        _loop ??= Task.Run(() => RunAsync(cancellationToken), CancellationToken.None);
        return Task.CompletedTask;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetime.Token);

        while (!linked.IsCancellationRequested)
        {
            try
            {
                Update();
                var interval = string.Equals(
                    _scenes.ActiveId,
                    "system",
                    StringComparison.OrdinalIgnoreCase)
                    ? TimeSpan.FromSeconds(2)
                    : TimeSpan.FromSeconds(10);
                await Task.Delay(interval, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.Error(
                    "quota_refresh_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = "system_scene_failed",
                        ["exceptionType"] = exception.GetType().Name
                    });
            }
        }
    }

    public void Update()
    {
        var cpu = ReadCpu();
        var memory = ReadMemory();
        var network = ReadNetwork();

        _scenes.Update(new ScenePacket(
            Id: "system",
            Primary: cpu.ToString(CultureInfo.InvariantCulture),
            Unit: "%",
            Metric1: memory.ToString(CultureInfo.InvariantCulture),
            Metric2: network,
            Status: "online"));
    }

    private int ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0;
        }

        var idleValue = idle.ToUInt64();
        var kernelValue = kernel.ToUInt64();
        var userValue = user.ToUInt64();

        var idleDelta = idleValue - _lastIdle;
        var kernelDelta = kernelValue - _lastKernel;
        var userDelta = userValue - _lastUser;
        _lastIdle = idleValue;
        _lastKernel = kernelValue;
        _lastUser = userValue;

        var total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0;
        }

        var busy = total > idleDelta ? total - idleDelta : 0;
        return (int)Math.Clamp(busy * 100 / total, 0, 100);
    }

    private static int ReadMemory()
    {
        var status = new MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
        };

        return GlobalMemoryStatusEx(ref status)
            ? (int)Math.Clamp(status.MemoryLoad, 0, 100)
            : 0;
    }

    private string ReadNetwork()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _networkInterfacesAt >= TimeSpan.FromSeconds(30))
        {
            _networkInterfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(network =>
                    network.OperationalStatus == OperationalStatus.Up &&
                    network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .ToArray();
            _networkInterfacesAt = now;
        }

        long total = 0;
        foreach (var network in _networkInterfaces)
        {
            try
            {
                var stats = network.GetIPv4Statistics();
                total += stats.BytesReceived + stats.BytesSent;
            }
            catch
            {
            }
        }

        var seconds = (now - _lastNetworkAt).TotalSeconds;
        var bytesPerSecond = seconds > 0 && _lastNetworkAt != default
            ? Math.Max(0, (total - _lastNetworkBytes) / seconds)
            : 0;
        _lastNetworkBytes = total;
        _lastNetworkAt = now;

        return bytesPerSecond switch
        {
            >= 1_000_000 => $"{bytesPerSecond / 1_000_000:0.0}M",
            >= 1_000 => $"{bytesPerSecond / 1_000:0}K",
            _ => $"{bytesPerSecond:0}B"
        };
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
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

        _lifetime.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;

        public readonly ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out FileTime idleTime,
        out FileTime kernelTime,
        out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
