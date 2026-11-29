using System.Runtime.ExceptionServices;
using CodexBridge.Codex;
using CodexBridge.Models;

namespace CodexBridge.Services;

public sealed class RefreshCoordinator : IAsyncDisposable
{
    private static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromSeconds(30);

    private readonly IQuotaReader _quotaReader;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _refreshInterval;
    private readonly SynchronizationContext? _synchronizationContext;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly object _lifecycleSync = new();
    private readonly CancellationTokenSource _timerCancellation = new();

    private MonitorState _currentState = MonitorState.Starting;
    private Task? _startupTask;
    private Task? _timerTask;
    private Task? _stopTask;
    private bool _stopped;

    public RefreshCoordinator(
        IQuotaReader quotaReader,
        TimeProvider timeProvider,
        TimeSpan? refreshInterval = null,
        SynchronizationContext? synchronizationContext = null)
    {
        _quotaReader = quotaReader ?? throw new ArgumentNullException(nameof(quotaReader));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _refreshInterval = refreshInterval ?? DefaultRefreshInterval;
        _synchronizationContext = synchronizationContext ?? SynchronizationContext.Current;
    }

    public MonitorState CurrentState => Volatile.Read(ref _currentState);

    public event EventHandler<MonitorState>? StateChanged;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_lifecycleSync)
        {
            ThrowIfStopped();
            if (_startupTask is not null)
            {
                return _startupTask;
            }

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _startupTask = completion.Task;
            _ = CompleteStartupAsync(completion, cancellationToken);
            return completion.Task;
        }
    }

    public Task RefreshAsync(CancellationToken cancellationToken) =>
        RefreshCoreAsync(cancellationToken, waitForGate: false);

    private async Task CompleteStartupAsync(
        TaskCompletionSource completion,
        CancellationToken cancellationToken)
    {
        try
        {
            await RefreshCoreAsync(cancellationToken, waitForGate: true).ConfigureAwait(false);
            lock (_lifecycleSync)
            {
                if (!_stopped)
                {
                    _timerTask = RunTimerLoopAsync(_timerCancellation.Token);
                }
            }

            completion.TrySetResult();
        }
        catch (OperationCanceledException exception)
        {
            lock (_lifecycleSync)
            {
                if (ReferenceEquals(_startupTask, completion.Task))
                {
                    _startupTask = null;
                }
            }

            completion.TrySetCanceled(exception.CancellationToken);
        }
        catch (Exception exception)
        {
            lock (_lifecycleSync)
            {
                if (ReferenceEquals(_startupTask, completion.Task))
                {
                    _startupTask = null;
                }
            }

            completion.TrySetException(exception);
        }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken, bool waitForGate)
    {
        lock (_lifecycleSync)
        {
            ThrowIfStopped();
        }

        bool entered;
        if (waitForGate)
        {
            await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            entered = true;
        }
        else
        {
            entered = await _refreshGate.WaitAsync(0, cancellationToken).ConfigureAwait(false);
        }

        if (!entered)
        {
            return;
        }

        try
        {
            lock (_lifecycleSync)
            {
                ThrowIfStopped();
            }

            try
            {
                var snapshot = await _quotaReader.ReadAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                await PublishAsync(
                    new MonitorState(MonitorStatus.Online, snapshot, null),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (CodexNotInstalledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await PublishAsync(new MonitorState(
                    MonitorStatus.NotInstalled,
                    CurrentState.Snapshot,
                    "未检测到 Codex CLI"), cancellationToken).ConfigureAwait(false);
            }
            catch (CodexSignedOutException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await PublishAsync(new MonitorState(
                    MonitorStatus.SignedOut,
                    CurrentState.Snapshot,
                    "请先运行 codex login 完成登录"), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var snapshot = CurrentState.Snapshot;
                await PublishAsync(snapshot is null
                    ? new MonitorState(MonitorStatus.Error, null, "暂时无法读取 Codex 用量")
                    : new MonitorState(MonitorStatus.Stale, snapshot, "数据可能已过期"),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public Task StopAsync()
    {
        lock (_lifecycleSync)
        {
            if (_stopTask is not null)
            {
                return _stopTask;
            }

            _stopped = true;
            _timerCancellation.Cancel();
            _stopTask = StopCoreAsync(_timerTask);
            return _stopTask;
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private async Task RunTimerLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_refreshInterval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await RefreshAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task StopCoreAsync(Task? timerTask)
    {
        ExceptionDispatchInfo? timerFailure = null;
        try
        {
            if (timerTask is not null)
            {
                await timerTask.ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            timerFailure = ExceptionDispatchInfo.Capture(exception);
        }

        await _refreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _quotaReader.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
            _timerCancellation.Dispose();
        }

        timerFailure?.Throw();
    }

    private Task PublishAsync(MonitorState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_synchronizationContext is null ||
            ReferenceEquals(SynchronizationContext.Current, _synchronizationContext))
        {
            PublishInline(state);
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Shutdown must not depend on the UI thread. OnExit blocks that thread
        // while waiting for StopAsync; if a publication is already queued, only
        // this registration can release the wait. The posted callback will then
        // observe the cancellation and become a no-op.
        var cancellationRegistration = cancellationToken.Register(
            static state => ((TaskCompletionSource)state!).TrySetCanceled(),
            completion);
        _ = completion.Task.ContinueWith(
            static (_, state) => ((CancellationTokenRegistration)state!).Dispose(),
            cancellationRegistration,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        _synchronizationContext.Post(
            static value =>
            {
                var publication = (Publication)value!;
                try
                {
                    if (publication.CancellationToken.IsCancellationRequested)
                    {
                        publication.Completion.TrySetCanceled(publication.CancellationToken);
                        return;
                    }

                    publication.Owner.PublishInline(publication.State);
                    publication.Completion.TrySetResult();
                }
                catch (Exception exception)
                {
                    publication.Completion.TrySetException(exception);
                }
            },
            new Publication(this, state, completion, cancellationToken));
        return completion.Task;
    }

    private void PublishInline(MonitorState state)
    {
        Volatile.Write(ref _currentState, state);
        StateChanged?.Invoke(this, state);
    }

    private void ThrowIfStopped()
    {
        if (_stopped)
        {
            throw new ObjectDisposedException(nameof(RefreshCoordinator));
        }
    }

    private sealed record Publication(
        RefreshCoordinator Owner,
        MonitorState State,
        TaskCompletionSource Completion,
        CancellationToken CancellationToken);
}
