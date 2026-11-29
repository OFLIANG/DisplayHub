using System.Globalization;
using CodexBridge.Bridge;
using CodexBridge.Scenes;
using CodexBridge.Services;

namespace CodexBridge.Providers;

public sealed class ClockSceneProvider : IAsyncDisposable
{
    private readonly SceneStore _scenes;
    private readonly BeijingClock _clock;
    private readonly DeviceSettingsStore _settings;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;
    private bool _disposed;

    public ClockSceneProvider(
        SceneStore scenes,
        BeijingClock clock,
        DeviceSettingsStore settings)
    {
        _scenes = scenes;
        _clock = clock;
        _settings = settings;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _loop ??= Task.Run(() => RunAsync(cancellationToken), CancellationToken.None);
        Update();
        return Task.CompletedTask;
    }

    public void Update()
    {
        var now = _clock.ChinaNow;
        var mode = _settings.Current.ClockMode;
        _scenes.Update(new ScenePacket(
            Id: "clock",
            Primary: now.ToString("HH:mm", CultureInfo.InvariantCulture),
            Metric1: now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Metric2: now.ToString("dddd", CultureInfo.InvariantCulture).ToUpperInvariant(),
            Metric3: mode == "flip" ? string.Empty : now.ToString("ss", CultureInfo.InvariantCulture),
            Status: string.Empty,
            Footer: string.Empty,
            ClockMode: mode == "tech" ? string.Empty : mode));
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
                var interval = string.Equals(
                    _scenes.ActiveId,
                    "clock",
                    StringComparison.OrdinalIgnoreCase)
                    ? TimeSpan.FromSeconds(1)
                    : TimeSpan.FromSeconds(5);
                await Task.Delay(interval, linked.Token).ConfigureAwait(false);
                Update();
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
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
}
