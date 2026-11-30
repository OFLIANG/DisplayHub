using System.Runtime.InteropServices;
using System.Windows.Interop;
using CodexBridge.Scenes;

namespace CodexBridge.Services;

/// <summary>
/// Registers the scene hotkeys from the current SceneCatalog order. The keys
/// are fully configurable; scene 1 is not forced to Ctrl+Alt+1.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint VkOemPeriod = 0xBE;
    private const int CycleHotkeyId = 0x50FF;

    private readonly DiagnosticLogger _logger;
    private readonly HwndSource _source;
    private readonly Dictionary<int, string> _sceneByHotkey = new();
    private int _nextId = 0x5100;
    private bool _cycleRegistered;
    private bool _disposed;

    public HotkeyService(DiagnosticLogger logger)
    {
        _logger = logger;
        var parameters = new HwndSourceParameters("DisplayHubHotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3)
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        Reload(SceneCatalog.All);
    }

    public event EventHandler<string>? Pressed;
    public event EventHandler? CyclePressed;

    public void Reload(IReadOnlyList<SceneDescriptor> scenes)
    {
        if (_disposed)
        {
            return;
        }

        if (!_source.Dispatcher.CheckAccess())
        {
            _source.Dispatcher.BeginInvoke(new Action(() => Reload(scenes)));
            return;
        }

        foreach (var id in _sceneByHotkey.Keys)
        {
            UnregisterHotKey(_source.Handle, id);
        }

        _sceneByHotkey.Clear();
        if (_cycleRegistered)
        {
            UnregisterHotKey(_source.Handle, CycleHotkeyId);
            _cycleRegistered = false;
        }

        _cycleRegistered = RegisterHotKey(
            _source.Handle,
            CycleHotkeyId,
            ModControl | ModAlt | ModShift,
            VkOemPeriod);
        if (!_cycleRegistered)
        {
            _logger.Error(
                "hotkey_failed",
                new Dictionary<string, string?>
                {
                    ["status"] = "cycle",
                    ["errorCode"] = "Ctrl+Alt+>"
                });
        }

        foreach (var scene in scenes)
        {
            if (!ShortcutBinding.TryParse(
                    scene.Id,
                    scene.Shortcut,
                    out var binding,
                    out var error) ||
                binding is null)
            {
                _logger.Error(
                    "hotkey_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = scene.Id,
                        ["errorCode"] = error
                    });
                continue;
            }

            var id = _nextId++;
            if (!RegisterHotKey(
                    _source.Handle,
                    id,
                    binding.Modifiers,
                    binding.VirtualKey))
            {
                _logger.Error(
                    "hotkey_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = scene.Id,
                        ["errorCode"] = binding.Display
                    });
                continue;
            }

            _sceneByHotkey[id] = scene.Id;
        }
    }

    private IntPtr WndProc(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (message == WmHotkey &&
            _sceneByHotkey.TryGetValue(wParam.ToInt32(), out var sceneId))
        {
            Pressed?.Invoke(this, sceneId);
            handled = true;
        }
        else if (message == WmHotkey && wParam.ToInt32() == CycleHotkeyId)
        {
            CyclePressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var id in _sceneByHotkey.Keys)
        {
            UnregisterHotKey(_source.Handle, id);
        }

        _sceneByHotkey.Clear();
        if (_cycleRegistered)
        {
            UnregisterHotKey(_source.Handle, CycleHotkeyId);
            _cycleRegistered = false;
        }

        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
