using System.Runtime.InteropServices;
using System.Windows.Interop;
using CodexBridge.Services;

namespace CodexBridge.Services;

/// <summary>
/// Global Ctrl+Alt+1..4 hotkeys. Uses a message-only window so it works while
/// another application has focus.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;

    private readonly DiagnosticLogger _logger;
    private readonly HwndSource _source;
    private readonly int[] _ids = new int[5];
    private bool _disposed;

    public HotkeyService(DiagnosticLogger logger)
    {
        _logger = logger;

        var parameters = new HwndSourceParameters("DisplayHubHotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        for (var index = 0; index < _ids.Length; index++)
        {
            var id = 0x5100 + index;
            _ids[index] = id;
            if (!RegisterHotKey(
                    _source.Handle,
                    id,
                    ModControl | ModAlt,
                    (uint)('1' + index)))
            {
                _logger.Error(
                    "hotkey_failed",
                    new Dictionary<string, string?>
                    {
                        ["status"] = $"register_{index + 1}"
                    });
            }
        }
    }

    public event EventHandler<int>? Pressed;

    private IntPtr WndProc(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (message == WmHotkey)
        {
            var id = wParam.ToInt32();
            var index = Array.IndexOf(_ids, id);
            if (index >= 0)
            {
                Pressed?.Invoke(this, index);
                handled = true;
            }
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
        foreach (var id in _ids)
        {
            if (id != 0)
            {
                UnregisterHotKey(_source.Handle, id);
            }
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
