using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using CodexBridge.Models;
using CodexBridge.Services;

namespace CodexBridge.Codex;

public sealed class CodexNotInstalledException : Exception
{
    public CodexNotInstalledException()
        : base("未检测到 Codex，请先安装 Codex CLI。")
    {
    }
}

public sealed class CodexSignedOutException : Exception
{
    public CodexSignedOutException()
        : base("Codex 尚未登录 ChatGPT，请先完成登录。")
    {
    }
}

public sealed class CodexProtocolException : Exception
{
    public CodexProtocolException()
        : base("Codex 返回了无法识别的配额数据。")
    {
    }
}

public sealed class CodexRateLimitClient : IQuotaReader
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private readonly Func<string?> _executableLocator;
    private readonly Func<string, IAppServerProcess> _processFactory;
    private readonly Func<TextReader, TextWriter, IJsonLineRpcClient> _rpcFactory;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IAppServerProcess? _process;
    private IJsonLineRpcClient? _rpc;
    private bool _disposed;

    public CodexRateLimitClient(
        Func<string?> executableLocator,
        Func<string, IAppServerProcess> processFactory,
        Func<TextReader, TextWriter, IJsonLineRpcClient> rpcFactory,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(executableLocator);
        ArgumentNullException.ThrowIfNull(processFactory);
        ArgumentNullException.ThrowIfNull(rpcFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _executableLocator = executableLocator;
        _processFactory = processFactory;
        _rpcFactory = rpcFactory;
        _timeProvider = timeProvider;
    }

    public async Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
                    return await ReadCoreAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (IsTransient(exception))
                {
                    await ResetBrokenSessionAsync().ConfigureAwait(false);

                    cancellationToken.ThrowIfCancellationRequested();

                    if (attempt == 1)
                    {
                        throw;
                    }

                    var retryDelay = TimeSpan.FromMilliseconds(Random.Shared.Next(250, 501));
                    await Task.Delay(retryDelay, _timeProvider, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            throw new InvalidOperationException("The retry loop completed unexpectedly.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);

        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await ResetSessionAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_rpc is not null)
        {
            return;
        }

        var executablePath = _executableLocator();

        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new CodexNotInstalledException();
        }

        try
        {
            _process = _processFactory(executablePath);
            await _process.StartAsync(cancellationToken).ConfigureAwait(false);
            _rpc = _rpcFactory(_process.StandardOutput, _process.StandardInput);

            await _rpc.RequestAsync(
                    "initialize",
                    new
                    {
                        protocolVersion = "2025-03-26",
                        clientInfo = new
                        {
                            name = "codex-bridge",
                            title = "Codex Bridge",
                            version = "0.1.0"
                        },
                        capabilities = new
                        {
                            experimentalApi = true
                        }
                    },
                    RequestTimeout,
                    cancellationToken)
                .ConfigureAwait(false);
            await _rpc.NotifyAsync("initialized", null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            await ResetBrokenSessionAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<QuotaSnapshot> ReadCoreAsync(CancellationToken cancellationToken)
    {
        var accountResult = await _rpc!.RequestAsync(
                "account/read",
                new { refreshToken = false },
                RequestTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        var accountResponse = Deserialize<AccountReadResponse>(accountResult);

        if (accountResponse.Account is null ||
            !string.Equals(
                accountResponse.Account.Type,
                "chatgpt",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new CodexSignedOutException();
        }

        var rateLimitsResult = await _rpc.RequestAsync(
                "account/rateLimits/read",
                null,
                RequestTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        var rateLimitsResponse = Deserialize<RateLimitsReadResponse>(rateLimitsResult);

        var selectedRateLimits = rateLimitsResponse.RateLimitsByLimitId?
            .Where(entry => string.Equals(
                entry.Key,
                "codex",
                StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.Value)
            .FirstOrDefault() ?? rateLimitsResponse.RateLimits;

        if (selectedRateLimits is null)
        {
            throw new CodexProtocolException();
        }

        return QuotaMapper.Map(
            selectedRateLimits,
            _timeProvider.GetUtcNow(),
            codexVersion: null);
    }

    private static T Deserialize<T>(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object)
        {
            throw new CodexProtocolException();
        }

        try
        {
            return result.Deserialize<T>(SerializerOptions)
                ?? throw new CodexProtocolException();
        }
        catch (JsonException)
        {
            throw new CodexProtocolException();
        }
    }

    private static bool IsTransient(Exception exception) =>
        exception is IOException or ObjectDisposedException ||
        exception is RpcException { Code: -32001 };

    private async Task ResetBrokenSessionAsync()
    {
        try
        {
            await ResetSessionAsync().ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private async Task ResetSessionAsync()
    {
        var rpc = _rpc;
        var process = _process;
        _rpc = null;
        _process = null;
        Exception? firstFailure = null;

        if (rpc is not null)
        {
            try
            {
                await rpc.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                firstFailure = exception;
            }
        }

        if (process is not null)
        {
            try
            {
                await process.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                firstFailure ??= exception;
            }
        }

        if (firstFailure is not null)
        {
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }
    }
}
