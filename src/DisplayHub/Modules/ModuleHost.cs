using CodexBridge.Bridge;
using CodexBridge.Scenes;
using CodexBridge.Services;

namespace CodexBridge.Modules;

/// <summary>
/// Owns module activation. A module is started only while its scene is active
/// and stopped when another scene is selected. One module failing never stops
/// the host or another module.
/// </summary>
public sealed class ModuleHost : IAsyncDisposable
{
    private readonly SceneStore _scenes;
    private readonly SerialDeviceBridge? _serial;
    private readonly DiagnosticLogger _logger;
    private readonly Dictionary<string, IDisplayModule> _modules;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _activeModuleId;
    private bool _started;
    private bool _disposed;

    public ModuleHost(
        SceneStore scenes,
        SerialDeviceBridge? serial,
        DiagnosticLogger logger,
        IEnumerable<IDisplayModule> modules)
    {
        _scenes = scenes;
        _serial = serial;
        _logger = logger;
        _modules = modules.ToDictionary(module => module.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var module in _modules.Values)
        {
            _scenes.Update(module.Placeholder);
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _scenes.ActiveChanged += OnActiveChanged;
        _scenes.DeviceActiveChanged += OnActiveChanged;
        if (_serial is not null)
        {
            _serial.DeviceKeyEvent += OnDeviceKey;
        }

        await ActivateForAsync(_scenes.ActiveId, cancellationToken).ConfigureAwait(false);
    }

    private void OnActiveChanged(object? sender, string id) =>
        _ = ActivateForAsync(id, CancellationToken.None);

    private async Task ActivateForAsync(string id, CancellationToken cancellationToken)
    {
        if (!_started || _disposed)
        {
            return;
        }

        var next = _modules.TryGetValue(id, out var module) ? module : null;
        if (ReferenceEquals(next, _activeModuleId is null ? null : _modules[_activeModuleId]))
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeModuleId is not null &&
                _modules.TryGetValue(_activeModuleId, out var previous))
            {
                try
                {
                    await previous.DeactivateAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    LogFailure("deactivate", previous.Id, exception);
                }
            }

            _activeModuleId = next?.Id;
            if (next is null)
            {
                return;
            }

            try
            {
                await next.ActivateAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                LogFailure("activate", next.Id, exception);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> HandleActionAsync(
        string moduleId,
        string action,
        CancellationToken cancellationToken)
    {
        if (!_started || _disposed)
        {
            return false;
        }

        var activeId = _activeModuleId;
        if (activeId is null ||
            !string.Equals(activeId, moduleId, StringComparison.OrdinalIgnoreCase) ||
            !_modules.TryGetValue(activeId, out var module))
        {
            return false;
        }

        try
        {
            await module.HandleDeviceKeyAsync(action, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception)
        {
            LogFailure("shortcut", module.Id, exception);
            return false;
        }
    }

    private void OnDeviceKey(object? sender, string key)
    {
        var activeId = _activeModuleId;
        if (activeId is null || !_modules.TryGetValue(activeId, out var module))
        {
            return;
        }

        _ = HandleKeyAsync(module, key);
    }

    private async Task HandleKeyAsync(IDisplayModule module, string key)
    {
        try
        {
            await module.HandleDeviceKeyAsync(key, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogFailure("key", module.Id, exception);
        }
    }

    private void LogFailure(string operation, string moduleId, Exception exception)
    {
        try
        {
            _logger.Error("module_failed", new Dictionary<string, string?>
            {
                ["status"] = $"{operation}:{moduleId}",
                ["exceptionType"] = exception.GetType().Name
            });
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
        _started = false;
        _scenes.ActiveChanged -= OnActiveChanged;
        _scenes.DeviceActiveChanged -= OnActiveChanged;
        if (_serial is not null)
        {
            _serial.DeviceKeyEvent -= OnDeviceKey;
        }

        if (_activeModuleId is not null &&
            _modules.TryGetValue(_activeModuleId, out var active))
        {
            try
            {
                await active.DeactivateAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _activeModuleId = null;
        foreach (var module in _modules.Values)
        {
            try
            {
                await module.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _gate.Dispose();
    }
}
