using System.Net;
using System.Net.Sockets;

namespace CodexBridge.Services;

/// <summary>
/// Beijing time (UTC+8, no DST) with a best-effort SNTP offset so the clock is
/// not dependent on the PC's local time zone. If NTP is blocked, the Windows
/// UTC clock is used as-is.
/// </summary>
public sealed class BeijingClock : IAsyncDisposable
{
    private static readonly DateTimeOffset NtpEpoch =
        new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly TimeZoneInfo _chinaTime;
    private readonly CancellationTokenSource _lifetime = new();
    private long _offsetTicks;
    private Task? _loop;
    private bool _disposed;

    public BeijingClock()
    {
        _chinaTime = ResolveChinaTimeZone();
    }

    public DateTimeOffset Now =>
        DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref _offsetTicks));

    public DateTimeOffset ChinaNow => TimeZoneInfo.ConvertTime(Now, _chinaTime);

    public TimeZoneInfo ChinaTimeZone => _chinaTime;

    public Task StartAsync(CancellationToken cancellationToken)
    {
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
            await SyncOnceAsync(linked.Token).ConfigureAwait(false);
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(30), linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task SyncOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            using var udp = new UdpClient();
            udp.Connect("ntp.aliyun.com", 123);

            var request = new byte[48];
            request[0] = 0x1B; // LI=0, VN=3, Mode=3 (client)
            await udp.SendAsync(request, request.Length).ConfigureAwait(false);
            var response = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
            if (response.Buffer.Length < 48)
            {
                return;
            }

            var seconds = ReadUInt32(response.Buffer, 40);
            var fraction = ReadUInt32(response.Buffer, 44);
            if (seconds == 0)
            {
                return;
            }

            var serverTime = NtpEpoch
                .AddSeconds(seconds)
                .AddTicks((long)(fraction * (10_000_000.0 / uint.MaxValue)));
            var offset = serverTime - DateTimeOffset.UtcNow;
            if (Math.Abs(offset.TotalSeconds) < 60)
            {
                Interlocked.Exchange(ref _offsetTicks, offset.Ticks);
            }
        }
        catch
        {
            // Keep the Windows UTC clock as fallback.
        }
    }

    private static uint ReadUInt32(byte[] buffer, int offset) =>
        (uint)(buffer[offset] << 24 |
               buffer[offset + 1] << 16 |
               buffer[offset + 2] << 8 |
               buffer[offset + 3]);

    private static TimeZoneInfo ResolveChinaTimeZone()
    {
        foreach (var id in new[] { "China Standard Time", "Asia/Shanghai" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "China Standard Time (fallback)",
            TimeSpan.FromHours(8),
            "China Standard Time",
            "China Standard Time");
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        return ValueTask.CompletedTask;
    }
}
