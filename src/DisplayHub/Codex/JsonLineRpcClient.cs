using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

namespace CodexBridge.Codex;

public sealed class JsonLineRpcClient : IJsonLineRpcClient
{
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly Action<string> _diagnosticSink;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly CancellationTokenSource _transportCancellation = new();
    private readonly object _lifecycleLock = new();
    private readonly Task _readLoop;
    private Task? _disposeTask;
    private Func<Exception>? _terminalExceptionFactory;
    private long _nextId;
    private bool _disposed;

    public JsonLineRpcClient(
        TextReader input,
        TextWriter output,
        Action<string> diagnosticSink)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(diagnosticSink);

        _input = input;
        _output = output;
        _diagnosticSink = diagnosticSink;
        _readLoop = ReadLoopAsync();
    }

    public async Task<JsonElement> RequestAsync(
        string method,
        object? parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);

        using var timeoutCancellation = new CancellationTokenSource(timeout);
        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutCancellation.Token);
        var operationToken = operationCancellation.Token;

        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Func<Exception>? terminalExceptionFactory;

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            terminalExceptionFactory = _terminalExceptionFactory;

            if (terminalExceptionFactory is null)
            {
                _pending[id] = completion;
            }
        }

        if (terminalExceptionFactory is not null)
        {
            throw terminalExceptionFactory();
        }

        try
        {
            await WriteMessageAsync(
                    CreateRequestMessage(id, method, parameters),
                    operationToken)
                .ConfigureAwait(false);
            return await completion.Task
                .WaitAsync(operationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _pending.TryRemove(id, out _);
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _pending.TryRemove(id, out _);
            var terminalException = CreateTerminalException();

            if (terminalException is not null)
            {
                throw terminalException;
            }

            if (timeoutCancellation.IsCancellationRequested)
            {
                throw new TimeoutException("The RPC request timed out.");
            }

            throw;
        }
        catch
        {
            _pending.TryRemove(id, out _);
            throw;
        }
    }

    public async Task NotifyAsync(
        string method,
        object? parameters,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        Func<Exception>? terminalExceptionFactory;

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            terminalExceptionFactory = _terminalExceptionFactory;
        }

        if (terminalExceptionFactory is not null)
        {
            throw terminalExceptionFactory();
        }

        try
        {
            await WriteMessageAsync(
                    CreateNotificationMessage(method, parameters),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            var terminalException = CreateTerminalException();

            if (terminalException is not null)
            {
                throw terminalException;
            }

            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        TaskCompletionSource? disposeCompletion = null;
        Task disposeTask;

        lock (_lifecycleLock)
        {
            if (_disposeTask is null)
            {
                _disposed = true;
                _terminalExceptionFactory ??=
                    () => new OperationCanceledException(_transportCancellation.Token);
                disposeCompletion = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _disposeTask = disposeCompletion.Task;
            }

            disposeTask = _disposeTask;
        }

        if (disposeCompletion is not null)
        {
            _ = CompleteDisposeAsync(disposeCompletion);
        }

        return new ValueTask(disposeTask);
    }

    private static string CreateRequestMessage(
        long id,
        string method,
        object? parameters)
    {
        var message = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["method"] = method
        };

        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        return JsonSerializer.Serialize(message);
    }

    private static string CreateNotificationMessage(string method, object? parameters)
    {
        var message = new Dictionary<string, object?>
        {
            ["method"] = method
        };

        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        return JsonSerializer.Serialize(message);
    }

    private async Task WriteMessageAsync(string message, CancellationToken cancellationToken)
    {
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _transportCancellation.Token);
        var writeCancellation = linkedCancellation.Token;

        await _writeGate.WaitAsync(writeCancellation).ConfigureAwait(false);

        try
        {
            await _output.WriteLineAsync(message.AsMemory(), writeCancellation)
                .ConfigureAwait(false);
            await _output.FlushAsync(writeCancellation).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var line = await _input
                    .ReadLineAsync(_transportCancellation.Token)
                    .ConfigureAwait(false);

                if (line is null)
                {
                    TransitionToTerminal(
                        () => new EndOfStreamException("The RPC input stream ended."));
                    return;
                }

                ProcessLine(line);
            }
        }
        catch (OperationCanceledException)
            when (_transportCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            TransitionToTerminal(() => exception);
        }
    }

    private void ProcessLine(string line)
    {
        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            ReportDiagnostic("rpc_invalid_json");
            return;
        }

        using (document)
        {
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("id", out var idElement) ||
                idElement.ValueKind != JsonValueKind.Number ||
                !idElement.TryGetInt64(out var id))
            {
                return;
            }

            if (TryCreateRpcException(root, out var rpcException))
            {
                if (_pending.TryRemove(id, out var errorCompletion))
                {
                    errorCompletion.TrySetException(rpcException);
                }

                return;
            }

            if (root.TryGetProperty("result", out var result) &&
                _pending.TryRemove(id, out var resultCompletion))
            {
                resultCompletion.TrySetResult(result.Clone());
            }
        }
    }

    private static bool TryCreateRpcException(
        JsonElement root,
        out RpcException rpcException)
    {
        rpcException = null!;

        if (!root.TryGetProperty("error", out var error) ||
            error.ValueKind != JsonValueKind.Object ||
            !error.TryGetProperty("code", out var codeElement) ||
            codeElement.ValueKind != JsonValueKind.Number ||
            !codeElement.TryGetInt32(out var code) ||
            !error.TryGetProperty("message", out var messageElement) ||
            messageElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        JsonElement? data = error.TryGetProperty("data", out var dataElement)
            ? dataElement.Clone()
            : null;
        rpcException = new RpcException(code, messageElement.GetString()!, data);
        return true;
    }

    private async Task DisposeCoreAsync()
    {
        _transportCancellation.Cancel();
        FailPending(GetTerminalExceptionFactory());
        await _readLoop.ConfigureAwait(false);
    }

    private async Task CompleteDisposeAsync(TaskCompletionSource completion)
    {
        try
        {
            await DisposeCoreAsync().ConfigureAwait(false);
            completion.TrySetResult();
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    private void TransitionToTerminal(Func<Exception> exceptionFactory)
    {
        Func<Exception> terminalExceptionFactory;

        lock (_lifecycleLock)
        {
            _terminalExceptionFactory ??= exceptionFactory;
            terminalExceptionFactory = _terminalExceptionFactory;
        }

        _transportCancellation.Cancel();
        FailPending(terminalExceptionFactory);
    }

    private Exception? CreateTerminalException()
    {
        Func<Exception>? exceptionFactory;

        lock (_lifecycleLock)
        {
            exceptionFactory = _terminalExceptionFactory;
        }

        return exceptionFactory?.Invoke();
    }

    private Func<Exception> GetTerminalExceptionFactory()
    {
        lock (_lifecycleLock)
        {
            return _terminalExceptionFactory!;
        }
    }

    private void FailPending(Func<Exception> exceptionFactory)
    {
        foreach (var id in _pending.Keys)
        {
            if (_pending.TryRemove(id, out var completion))
            {
                completion.TrySetException(exceptionFactory());
            }
        }
    }

    private void ReportDiagnostic(string eventName)
    {
        try
        {
            _diagnosticSink(eventName);
        }
        catch (Exception)
        {
        }
    }
}
