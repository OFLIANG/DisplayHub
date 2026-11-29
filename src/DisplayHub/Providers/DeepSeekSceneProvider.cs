using System.Globalization;
using System.Net.Http;
using CodexBridge.Scenes;
using CodexBridge.Services;
using DeepSeekCost;

namespace CodexBridge.Providers;

/// <summary>
/// Reads local DSH sessions and turns token usage into a DeepSeek cost scene.
/// Balance is shown only when a DeepSeek API key is available (from the
/// DeepSeekCost settings or DEEPSEEK_API_KEY).
/// </summary>
public sealed class DeepSeekSceneProvider : IAsyncDisposable
{
    private static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(60);

    private readonly SceneStore _scenes;
    private readonly HarnessUsageReader _usage;
    private readonly DeepSeekBalanceClient _balance;
    private readonly HttpClient _http;
    private readonly CredentialStore _credentials;
    private readonly BeijingClock _clock;
    private readonly DiagnosticLogger _logger;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;
    private bool _disposed;

    public DeepSeekSceneProvider(
        SceneStore scenes,
        DiagnosticLogger logger,
        CredentialStore credentials,
        BeijingClock clock)
    {
        _scenes = scenes;
        _logger = logger;
        _credentials = credentials;
        _clock = clock;
        _usage = new HarnessUsageReader();
        _http = new HttpClient();
        _balance = new DeepSeekBalanceClient(_http);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _loop ??= Task.Run(() => RunAsync(cancellationToken), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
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
                await RefreshAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.Error(
                    "quota_refresh_failed",
                    new Dictionary<string, string?>
                    {
                        ["exceptionType"] = exception.GetType().Name
                    });
            }

            try
            {
                var interval = string.Equals(
                    _scenes.ActiveId,
                    "deepseek",
                    StringComparison.OrdinalIgnoreCase)
                    ? ActiveInterval
                    : IdleInterval;
                await Task.Delay(interval, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var usage = _usage.Read(_clock.Now);
        var status = usage.Warning is null ? "online" : "warn";
        var chinaNow = _clock.ChinaNow;
        var peak = DeepSeekPricing.IsPeak(_clock.Now);
        var peakText = BuildPeakText(chinaNow);
        decimal? balance = null;

        var apiKey = _credentials.GetDeepSeekApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            status = "setup";
        }
        else
        {
            try
            {
                var snapshot = await _balance
                    .GetAsync(apiKey, "CNY", cancellationToken)
                    .ConfigureAwait(false);
                balance = snapshot.Total;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is DeepSeekApiException or
                HttpRequestException or
                TaskCanceledException)
            {
                status = "warn";
                _logger.Error(
                    "quota_refresh_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = "deepseek_balance_failed",
                        ["exceptionType"] = exception.GetType().Name
                    });
            }
        }

        _scenes.Update(new ScenePacket(
            Id: "deepseek",
            Primary: balance?.ToString("0.00", CultureInfo.InvariantCulture) ?? "--",
            Unit: "CNY",
            Metric1: usage.TodayCost.ToString("0.00", CultureInfo.InvariantCulture),
            Metric2: usage.TotalCost.ToString("0.00", CultureInfo.InvariantCulture),
            Metric3: string.Empty,
            Status: status == "online" ? string.Empty : "!",
            Peak: peak,
            PeakText: peakText));
    }

    private static string BuildPeakText(DateTimeOffset chinaNow)
    {
        if (chinaNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return "ALL DAY";
        }

        var minutes = chinaNow.Hour * 60 + chinaNow.Minute;
        if (minutes < 9 * 60)
        {
            return "00:00-09:00";
        }

        if (minutes < 12 * 60)
        {
            return "09:00-12:00";
        }

        if (minutes < 14 * 60)
        {
            return "12:00-14:00";
        }

        if (minutes < 18 * 60)
        {
            return "14:00-18:00";
        }

        return "18:00-24:00";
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
        _refreshGate.Dispose();
        _http.Dispose();
    }
}
