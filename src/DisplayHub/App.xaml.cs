using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CodexBridge.Bridge;
using CodexBridge.Codex;
using CodexBridge.Models;
using CodexBridge.Modules;
using CodexBridge.Modules.Maimemo;
using CodexBridge.Providers;
using CodexBridge.Scenes;
using CodexBridge.Services;
using CodexBridge.Tray;
using CodexBridge.Views;
using CodexBridge.Web;

namespace CodexBridge;

public partial class App : System.Windows.Application
{
    static App()
    {
        // The tray app has no always-on visual. Software WPF rendering avoids
        // loading the D3D/GPU driver stack and its large private allocations
        // while still allowing the settings window to render normally.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
    }

    private const string SingleInstanceMutexName = @"Local\CodexBridge.SingleInstance";
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SuccessLogInterval = TimeSpan.FromMinutes(5);

    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private DiagnosticLogger? _logger;
    private RefreshCoordinator? _coordinator;
    private TrayIconService? _tray;
    private HttpDeviceBridge? _deviceBridge;
    private BleDeviceBridge? _bleBridge;
    private SerialDeviceBridge? _serialBridge;
    private DispatcherTimer? _deviceStatusTimer;
    private DeviceSettingsStore? _settingsStore;
    private CredentialStore? _credentials;
    private BeijingClock? _beijingClock;
    private SettingsWindow? _settingsWindow;
    private SceneStore? _scenes;
    private ScenePusher? _scenePusher;
    private DeepSeekSceneProvider? _deepSeek;
    private ClockSceneProvider? _clock;
    private SystemSceneProvider? _system;
    private HotkeyService? _hotkeys;
    private ShortcutSettingsStore? _shortcutStore;
    private ShortcutService? _shortcuts;
    private SceneLayoutStore? _sceneLayoutStore;
    private WebControlServer? _web;
    private ModuleHost? _moduleHost;
    private MaimemoModule? _maimemoModule;
    private bool _eventsWired;
    private bool _processHandlersWired;
    private MonitorStatus? _lastStatus;
    private DateTimeOffset _lastSuccessLogAt = DateTimeOffset.MinValue;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        WireProcessHandlers();

        try
        {
            if (StartupRegistration.TryHandleCommand(e.Args))
            {
                Shutdown();
                return;
            }

            if (CodexStartupRegistration.TryHandleRegistrationCommand(e.Args))
            {
                Shutdown();
                return;
            }

            _singleInstanceMutex = new Mutex(
                initiallyOwned: true,
                SingleInstanceMutexName,
                out _ownsSingleInstanceMutex);
            if (!_ownsSingleInstanceMutex)
            {
                Shutdown();
                return;
            }

            // Show the tray before waiting for Codex: --follow-codex can take
            // up to 30 seconds, and an invisible process is indistinguishable
            // from a broken install.
            ComposeApplication();
            _tray!.Show();
            _logger!.Info("app_started", new Dictionary<string, string?> { ["status"] = "starting" });

            try
            {
                await _web!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            }
            catch (Exception exception)
            {
                TryLogFailure("web_server_failed", exception);
            }

            if (e.Args.Any(arg => string.Equals(arg, "--settings", StringComparison.OrdinalIgnoreCase)))
            {
                OnSettingsRequested(this, EventArgs.Empty);
            }

            if (CodexStartupRegistration.ShouldFollowCodex(e.Args))
            {
                var detected = await CodexStartupRegistration
                    .WaitForCodexAsync(
                        _lifetimeCancellation.Token,
                        TimeSpan.FromSeconds(30))
                    .ConfigureAwait(true);
                if (!detected)
                {
                    TryLogInfo("codex_start_timeout", "timeout");
                }
            }

            await _bleBridge!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            await _serialBridge!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            await _moduleHost!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            await _beijingClock!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);

            // Start the cheap local providers first so the screen is useful
            // immediately; Codex/DeepSeek network refreshes must not block them.
            await _clock!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            await _system!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            await _deepSeek!.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            _scenePusher!.StartHeartbeat();

            await _coordinator!.StartAsync(_lifetimeCancellation.Token)
                .ConfigureAwait(true);
            _ = _scenePusher.PushAllAsync(_lifetimeCancellation.Token);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            BeginShutdown();
        }
        catch (Exception exception)
        {
            TryLogFailure("quota_refresh_failed", exception);
            BeginShutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        TryLogInfo("app_stopped", "stopping");
        TryCleanupStep(() => _deviceStatusTimer?.Stop());
        TryCleanupStep(_lifetimeCancellation.Cancel);

        TryWaitFor(_web?.DisposeAsync().AsTask(), "shutdown_timeout");
        TryWaitFor(_moduleHost?.DisposeAsync().AsTask(), "shutdown_timeout");
        TryCleanupStep(() => _hotkeys?.Dispose());
        TryCleanupStep(() => _shortcuts?.Dispose());
        TryWaitFor(_deepSeek?.DisposeAsync().AsTask(), "shutdown_timeout");
        TryWaitFor(_clock?.DisposeAsync().AsTask(), "shutdown_timeout");
        TryWaitFor(_system?.DisposeAsync().AsTask(), "shutdown_timeout");
        TryWaitFor(_serialBridge?.DisposeAsync().AsTask(), "shutdown_timeout");
        TryWaitFor(_beijingClock?.DisposeAsync().AsTask(), "shutdown_timeout");
        TryWaitFor(_scenePusher?.DisposeAsync().AsTask(), "shutdown_timeout");

        // Bounded waits: a stuck RPC or BLE stack must not keep the process alive
        // (and keep the single-instance mutex locked) after the user chose Exit.
        TryWaitFor(_coordinator?.StopAsync(), "shutdown_timeout");
        TryCleanupStep(() => _deviceBridge?.Dispose());
        TryWaitFor(_bleBridge?.DisposeAsync().AsTask(), "shutdown_timeout");

        UnwireEvents();
        UnwireProcessHandlers();
        TryCleanupStep(() => _tray?.Dispose());
        TryCleanupStep(() => _logger?.Dispose());
        ReleaseSingleInstanceMutex();
        _lifetimeCancellation.Dispose();
        base.OnExit(e);
    }

    private void ComposeApplication()
    {
        _logger = new DiagnosticLogger();
        _settingsStore = new DeviceSettingsStore(logger: _logger);
        _credentials = new CredentialStore();
        _beijingClock = new BeijingClock();

        var timeProvider = TimeProvider.System;
        var quotaReader = new CodexRateLimitClient(
            LocateCodexExecutable,
            executablePath => new AppServerProcess(
                executablePath,
                ["app-server", "--stdio"],
                _ => TryLogError("app_server_stderr", new Dictionary<string, string?> { ["status"] = "received" })),
            (reader, writer) => new JsonLineRpcClient(
                reader,
                writer,
                eventName => TryLogError(
                    eventName == "rpc_invalid_json" ? eventName : "rpc_invalid_json",
                    new Dictionary<string, string?> { ["status"] = "discarded" })),
            timeProvider);

        var uiContext = SynchronizationContext.Current ??
            new DispatcherSynchronizationContext(Dispatcher);
        _coordinator = new RefreshCoordinator(
            quotaReader,
            timeProvider,
            synchronizationContext: uiContext);
        _tray = new TrayIconService(new TrayIconRenderer());
        _deviceBridge = new HttpDeviceBridge(_settingsStore, _logger);
        _sceneLayoutStore = new SceneLayoutStore();
        SceneCatalog.Configure(SceneCatalog.FromLayout(_sceneLayoutStore.Load()));

        _bleBridge = new BleDeviceBridge(_settingsStore, _logger);
        _serialBridge = new SerialDeviceBridge(_logger);

        _scenes = new SceneStore();
        _maimemoModule = new MaimemoModule(_serialBridge, _logger);
        _maimemoModule.SetMuted(_settingsStore.Current.MaimemoMuted);
        _moduleHost = new ModuleHost(
            _scenes,
            _serialBridge,
            _logger,
            [_maimemoModule]);
        _scenePusher = new ScenePusher(
            _scenes,
            _settingsStore,
            _deviceBridge,
            _bleBridge,
            _logger,
            _serialBridge);
        _deepSeek = new DeepSeekSceneProvider(_scenes, _logger, _credentials, _beijingClock);
        _clock = new ClockSceneProvider(_scenes, _beijingClock, _settingsStore);
        _system = new SystemSceneProvider(_scenes, _logger);
        _hotkeys = new HotkeyService(_logger);
        _shortcutStore = new ShortcutSettingsStore();
        _shortcuts = new ShortcutService(_logger);
        _shortcuts.Apply(_shortcutStore.Load());
        _web = new WebControlServer(
            _scenes,
            _logger,
            ble: _bleBridge,
            serial: _serialBridge,
            settings: _settingsStore,
            credentials: _credentials,
            pusher: _scenePusher,
            clock: _clock);
        _tray.SetScenes(SceneCatalog.All, _scenes.ActiveId);
        _tray.UpdateSerialStatus(_serialBridge.IsOpen, _serialBridge.PortName);
        _deviceStatusTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _deviceStatusTimer.Tick += OnDeviceStatusTick;
        _deviceStatusTimer.Start();

        WireEvents();
        _tray.Update(_coordinator.CurrentState);
    }

    private static string? LocateCodexExecutable()
    {
        var knownPaths = new List<string>();
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            knownPaths.Add(Path.Combine(appData, "npm", "codex.cmd"));
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            knownPaths.Add(Path.Combine(localAppData, "Programs", "codex", "codex.exe"));
            AddDesktopCodexDirectories(knownPaths, localAppData);
        }

        return CodexExecutableLocator.Find(null, knownPaths) ??
            CodexExecutableLocator.Find(Environment.GetEnvironmentVariable("PATH"), []);
    }

    private static void AddDesktopCodexDirectories(
        ICollection<string> knownPaths,
        string localAppData)
    {
        var desktopBinRoot = Path.Combine(localAppData, "OpenAI", "Codex", "bin");
        try
        {
            foreach (var directory in Directory.GetDirectories(desktopBinRoot)
                         .OrderByDescending(Directory.GetLastWriteTimeUtc))
            {
                knownPaths.Add(directory);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
        }
    }

    private void WireEvents()
    {
        _coordinator!.StateChanged += OnStateChanged;
        if (_bleBridge is not null)
        {
            _bleBridge.ConnectionChanged += OnBleConnectionChanged;
        }
        _tray!.RefreshRequested += OnRefreshRequested;
        _tray.WebRequested += OnWebRequested;
        _tray.SettingsRequested += OnSettingsRequested;
        _tray.ExitRequested += OnExitRequested;
        _tray.SceneSelected += OnSceneSelected;
        _bleBridge!.DeviceSceneChanged += OnDeviceSceneChanged;
        _serialBridge!.DeviceSceneChanged += OnDeviceSceneChanged;
        _serialBridge.Connected += OnSerialConnected;
        if (_hotkeys is not null)
        {
            _hotkeys.Pressed += OnHotkeyPressed;
            _hotkeys.CyclePressed += OnCycleHotkeyPressed;
        }
        if (_shortcuts is not null)
        {
            _shortcuts.ActionPressed += OnShortcutPressed;
        }
        if (_scenes is not null)
        {
            _scenes.ActiveChanged += OnActiveSceneChanged;
        }
        _eventsWired = true;
    }

    private void UnwireEvents()
    {
        if (!_eventsWired)
        {
            return;
        }

        if (_coordinator is not null)
        {
            _coordinator.StateChanged -= OnStateChanged;
        }

        if (_bleBridge is not null)
        {
            _bleBridge.ConnectionChanged -= OnBleConnectionChanged;
        }

        if (_tray is not null)
        {
            _tray.RefreshRequested -= OnRefreshRequested;
            _tray.WebRequested -= OnWebRequested;
            _tray.SettingsRequested -= OnSettingsRequested;
            _tray.ExitRequested -= OnExitRequested;
            _tray.SceneSelected -= OnSceneSelected;
        }

        if (_hotkeys is not null)
        {
            _hotkeys.Pressed -= OnHotkeyPressed;
            _hotkeys.CyclePressed -= OnCycleHotkeyPressed;
        }
        if (_shortcuts is not null)
        {
            _shortcuts.ActionPressed -= OnShortcutPressed;
        }

        if (_bleBridge is not null)
        {
            _bleBridge.DeviceSceneChanged -= OnDeviceSceneChanged;
        }

        if (_serialBridge is not null)
        {
            _serialBridge.DeviceSceneChanged -= OnDeviceSceneChanged;
            _serialBridge.Connected -= OnSerialConnected;
        }

        if (_scenes is not null)
        {
            _scenes.ActiveChanged -= OnActiveSceneChanged;
        }

        _eventsWired = false;
    }

    private void WireProcessHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        _processHandlersWired = true;
    }

    private void UnwireProcessHandlers()
    {
        if (!_processHandlersWired)
        {
            return;
        }

        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        _processHandlersWired = false;
    }

    private void OnStateChanged(object? sender, MonitorState state)
    {
        try
        {
            _tray?.Update(state);
            LogStateTransition(state);

            if (state.Status != MonitorStatus.Starting)
            {
                _scenes?.Update(CodexSceneFactory.From(state));
            }
        }
        catch (Exception exception)
        {
            TryLogFailure("event_handler_failed", exception);
        }
    }

    private void OnSerialConnected(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess())
        {
            _tray?.UpdateSerialStatus(_serialBridge?.IsOpen == true, _serialBridge?.PortName);
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
            _tray?.UpdateSerialStatus(_serialBridge?.IsOpen == true, _serialBridge?.PortName)));
    }

    private void OnDeviceStatusTick(object? sender, EventArgs e)
    {
        _tray?.UpdateSerialStatus(_serialBridge?.IsOpen == true, _serialBridge?.PortName);
    }

    private void OnBleConnectionChanged(object? sender, BleConnectionState state)    {
        // BLE events are raised from a NimBLE thread; NotifyIcon and the rest of
        // the tray surface must stay on the UI thread.
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => OnBleConnectionChanged(sender, state)));
            return;
        }

        try
        {
            _tray?.UpdateBleStatus(state);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception exception)
        {
            TryLogFailure("event_handler_failed", exception);
        }
    }

    private async void OnRefreshRequested(object? sender, EventArgs e)
    {
        try
        {
            await _coordinator!.RefreshAsync(_lifetimeCancellation.Token)
                .ConfigureAwait(true);
            if (_deepSeek is not null)
            {
                await _deepSeek.RefreshAsync(_lifetimeCancellation.Token)
                    .ConfigureAwait(true);
            }
            _clock?.Update();
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            TryLogFailure("quota_refresh_failed", exception);
        }
    }

    private void OnSceneSelected(object? sender, string id) => _scenes?.Activate(id);

    private async void OnWebRequested(object? sender, EventArgs e)
    {
        try
        {
            if (_web is null)
            {
                return;
            }

            if (!_web.IsRunning)
            {
                await _web.StartAsync(_lifetimeCancellation.Token).ConfigureAwait(true);
            }

            Process.Start(new ProcessStartInfo(_web.LanUrl) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            TryLogFailure("web_server_failed", exception);
        }
    }

    private void OnDeviceSceneChanged(object? sender, string id)
    {
        if (_scenes?.ApplyDeviceActive(id) != true)
        {
            return;
        }

        _shortcuts?.SetModuleActive(
            string.Equals(id, "maimemo", StringComparison.OrdinalIgnoreCase));

        if (string.Equals(id, "clock", StringComparison.OrdinalIgnoreCase))
        {
            _clock?.Update();
        }
        else if (string.Equals(id, "system", StringComparison.OrdinalIgnoreCase))
        {
            _system?.Update();
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => _tray?.SetActiveScene(id)));
            return;
        }

        _tray?.SetActiveScene(id);
    }

    private void ApplySceneLayout(SceneLayoutSettings layout)
    {
        _sceneLayoutStore?.Save(layout);
        SceneCatalog.Configure(SceneCatalog.FromLayout(layout));
        _hotkeys?.Reload(SceneCatalog.All);
        _tray?.SetScenes(SceneCatalog.All, _scenes?.ActiveId ?? "clock");
        if (_scenePusher is not null)
        {
            _ = _scenePusher.PushAllAsync(_lifetimeCancellation.Token);
        }
    }

    private void OnHotkeyPressed(object? sender, string sceneId)
    {
        _scenes?.Activate(sceneId);
    }

    private void OnCycleHotkeyPressed(object? sender, EventArgs e)
    {
        var scenes = SceneCatalog.All;
        if (scenes.Count == 0)
        {
            return;
        }

        var current = -1;
        for (var index = 0; index < scenes.Count; index++)
        {
            if (string.Equals(
                    scenes[index].Id,
                    _scenes?.ActiveId,
                    StringComparison.OrdinalIgnoreCase))
            {
                current = index;
                break;
            }
        }

        var next = scenes[(current + 1 + scenes.Count) % scenes.Count];
        TryLogInfo("shortcut_pressed", "cycle");
        _scenes?.Activate(next.Id);
    }

    private void OnActiveSceneChanged(object? sender, string id)
    {
        _shortcuts?.SetModuleActive(
            string.Equals(id, "maimemo", StringComparison.OrdinalIgnoreCase));

        if (string.Equals(id, "clock", StringComparison.OrdinalIgnoreCase))
        {
            _clock?.Update();
        }
        else if (string.Equals(id, "system", StringComparison.OrdinalIgnoreCase))
        {
            _system?.Update();
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => _tray?.SetActiveScene(id)));
            return;
        }

        _tray?.SetActiveScene(id);
    }

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (_settingsWindow is null || !_settingsWindow.IsLoaded)
        {
            _settingsWindow = new SettingsWindow(
                _settingsStore!,
                _deviceBridge!,
                _bleBridge!,
                _coordinator!,
                _scenePusher!,
                _web!,
                _serialBridge!,
                _credentials!,
                _deepSeek!,
                _clock!,
                _shortcutStore!,
                _shortcuts!,
                _sceneLayoutStore!,
                ApplySceneLayout,
                mute => _maimemoModule?.SetMuted(mute),
                _lifetimeCancellation.Token);
        }
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void OnShortcutPressed(object? sender, string action)
    {
        TryLogInfo("shortcut_pressed", action);
        _ = HandleShortcutAsync(action);
    }

    private async Task HandleShortcutAsync(string action)
    {
        try
        {
            // Every Maimemo shortcut is scoped to the Maimemo scene.
            if (!string.Equals(_scenes?.ActiveId, "maimemo", StringComparison.OrdinalIgnoreCase))
            {
                TryLogInfo("shortcut_ignored", action);
                return;
            }

            if (string.Equals(action, "toggle", StringComparison.OrdinalIgnoreCase))
            {
                if (_maimemoModule?.IsManualWindowVisible == true)
                {
                    _maimemoModule.HideManualWindow();
                }
                else
                {
                    _maimemoModule?.ShowManualWindow();
                }

                return;
            }

            await _moduleHost!.HandleActionAsync(
                "maimemo",
                action,
                _lifetimeCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            TryLogFailure("shortcut_failed", exception);
        }
    }

    private void OnExitRequested(object? sender, EventArgs e) => BeginShutdown();

    private void BeginShutdown()
    {
        Shutdown();
    }

    private void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs e)
    {
        TryLogFailure("unhandled_exception", e.Exception);
        // A tray utility should report and keep running rather than vanish.
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            TryLogFailure("unhandled_exception", exception);
        }
    }

    private void LogStateTransition(MonitorState state)
    {
        if (_lastStatus != state.Status)
        {
            _lastStatus = state.Status;
            switch (state.Status)
            {
                case MonitorStatus.NotInstalled:
                    TryLogInfo("codex_not_found", "not_installed");
                    break;
                case MonitorStatus.SignedOut:
                    TryLogInfo("codex_signed_out", "signed_out");
                    break;
                case MonitorStatus.Stale:
                    TryLogError("quota_refresh_failed", new Dictionary<string, string?>
                    {
                        ["status"] = "stale"
                    });
                    break;
                case MonitorStatus.Error:
                    TryLogError("quota_refresh_failed", new Dictionary<string, string?>
                    {
                        ["status"] = "error"
                    });
                    break;
                case MonitorStatus.Online:
                    _lastSuccessLogAt = DateTimeOffset.UtcNow;
                    TryLogInfo("quota_refresh_succeeded", "online");
                    break;
            }
        }

        if (state.Status == MonitorStatus.Online &&
            DateTimeOffset.UtcNow - _lastSuccessLogAt >= SuccessLogInterval)
        {
            _lastSuccessLogAt = DateTimeOffset.UtcNow;
            TryLogInfo("quota_refresh_succeeded", "online");
        }
    }

    private void TryLogInfo(string eventName, string status) =>
        TryLog(eventName, status, isError: false);

    private void TryLogError(string eventName, string status) =>
        TryLog(eventName, status, isError: true);

    private void TryLog(string eventName, string status, bool isError)
    {
        try
        {
            var fields = new Dictionary<string, string?> { ["status"] = status };
            if (isError)
            {
                _logger?.Error(eventName, fields);
            }
            else
            {
                _logger?.Info(eventName, fields);
            }
        }
        catch
        {
        }
    }

    private void TryLogError(
        string eventName,
        IReadOnlyDictionary<string, string?>? fields = null)
    {
        try
        {
            _logger?.Error(eventName, fields);
        }
        catch
        {
        }
    }

    private void TryLogFailure(string eventName, Exception exception) =>
        TryLogError(eventName, new Dictionary<string, string?>
        {
            ["exceptionType"] = exception.GetType().Name
        });

    private void TryCleanupStep(Action action, string eventName = "shutdown_step_failed")
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            TryLogFailure(eventName, exception);
        }
    }

    private void TryWaitFor(Task? task, string eventName)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            if (!task.Wait(ShutdownTimeout))
            {
                TryLogError(eventName, new Dictionary<string, string?>
                {
                    ["status"] = "timeout"
                });
            }
        }
        catch (Exception exception)
        {
            TryLogFailure(eventName, exception);
        }
    }

    private void ReleaseSingleInstanceMutex()
    {
        if (_ownsSingleInstanceMutex)
        {
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
        }

        _ownsSingleInstanceMutex = false;
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
    }
}
