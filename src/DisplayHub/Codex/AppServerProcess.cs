using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace CodexBridge.Codex;

public interface IAppServerProcess : IAsyncDisposable
{
    TextWriter StandardInput { get; }
    TextReader StandardOutput { get; }
    bool HasExited { get; }
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}

public sealed class AppServerProcess : IAppServerProcess
{
    private static readonly TimeSpan GracefulShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly Process _process;
    private readonly Action<string> _diagnosticSink;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private Task _stderrDrainTask = Task.CompletedTask;
    private bool _started;
    private bool _disposed;

    public AppServerProcess(
        string executablePath,
        IReadOnlyList<string> arguments,
        Action<string> diagnosticSink)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(diagnosticSink);

        var isCommandScript = string.Equals(
            Path.GetExtension(executablePath),
            ".cmd",
            StringComparison.OrdinalIgnoreCase);
        var processExecutable = isCommandScript
            ? Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe"
            : executablePath;
        var startInfo = new ProcessStartInfo(processExecutable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (isCommandScript)
        {
            startInfo.ArgumentList.Add("/D");
            startInfo.ArgumentList.Add("/S");
            startInfo.ArgumentList.Add("/C");
            startInfo.ArgumentList.Add("CALL");
            startInfo.ArgumentList.Add(executablePath);
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        _process = new Process { StartInfo = startInfo };
        _diagnosticSink = diagnosticSink;
    }

    public TextWriter StandardInput =>
        _started
            ? _process.StandardInput
            : throw new InvalidOperationException("The app-server process has not started.");

    public TextReader StandardOutput =>
        _started
            ? _process.StandardOutput
            : throw new InvalidOperationException("The app-server process has not started.");

    public bool HasExited
    {
        get
        {
            if (!_started)
            {
                return false;
            }

            if (_disposed)
            {
                return true;
            }

            try
            {
                return _process.HasExited;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_started)
            {
                throw new InvalidOperationException("The app-server process has already started.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!_process.Start())
            {
                throw new InvalidOperationException("The app-server process could not be started.");
            }

            _started = true;
            _stderrDrainTask = Task.Run(DrainStandardErrorAsync, CancellationToken.None);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);

        try
        {
            if (_disposed || !_started)
            {
                return;
            }

            await StopCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lifecycleGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);

        try
        {
            if (_disposed)
            {
                return;
            }

            await StopCoreAsync(CancellationToken.None).ConfigureAwait(false);
            _disposed = true;
            _process.Dispose();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StopCoreAsync(CancellationToken cancellationToken)
    {
        if (!_started)
        {
            return;
        }

        if (IsAlive())
        {
            try
            {
                _process.StandardInput.Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        OperationCanceledException? cancellationException = null;

        if (IsAlive())
        {
            try
            {
                await _process.WaitForExitAsync(CancellationToken.None)
                    .WaitAsync(GracefulShutdownTimeout, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
            catch (OperationCanceledException exception)
                when (cancellationToken.IsCancellationRequested)
            {
                cancellationException = exception;
            }
        }

        if (IsAlive())
        {
            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (HasExitedAfterFailedKill())
            {
            }
            catch (Win32Exception) when (HasExitedAfterFailedKill())
            {
            }
        }

        if (IsAlive())
        {
            await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await _stderrDrainTask.ConfigureAwait(false);

        if (cancellationException is not null)
        {
            throw cancellationException;
        }
    }

    private async Task DrainStandardErrorAsync()
    {
        while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            try
            {
                _diagnosticSink(line);
            }
            catch (Exception)
            {
            }
        }
    }

    private bool HasExitedAfterFailedKill()
    {
        try
        {
            return _process.HasExited;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private bool IsAlive()
    {
        try
        {
            return !_process.HasExited;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
