using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using CodexBridge.Services;

namespace CodexBridge.Services;

public sealed class ShortcutBinding
{
    public required string Action { get; init; }
    public required string Display { get; init; }
    public uint Modifiers { get; init; }
    public uint VirtualKey { get; init; }

    public static bool TryParse(
        string action,
        string text,
        out ShortcutBinding? binding,
        out string? error)
    {
        binding = null;
        error = null;
        var parts = text
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = "快捷键不能为空";
            return false;
        }

        uint modifiers = 0;
        var keyText = string.Empty;
        foreach (var part in parts)
        {
            var token = part.Trim();
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= 0x0002;
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= 0x0001;
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= 0x0004;
            }
            else if (token.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= 0x0008;
            }
            else
            {
                keyText = token;
            }
        }

        if (string.IsNullOrWhiteSpace(keyText))
        {
            error = "缺少主键，例如 Ctrl+Alt+Space";
            return false;
        }

        var key = ParseKey(keyText);
        if (key == Key.None)
        {
            error = $"无法识别按键 {keyText}";
            return false;
        }

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0)
        {
            error = $"无法识别按键 {keyText}";
            return false;
        }

        binding = new ShortcutBinding
        {
            Action = action,
            Display = Format(key, ModifierKeysFromFlags(modifiers)) ?? text,
            Modifiers = modifiers,
            VirtualKey = virtualKey
        };
        return true;
    }

    public static string? Format(Key key, ModifierKeys modifiers)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            return null;
        }

        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            parts.Add("Win");
        }

        var name = key switch
        {
            >= Key.A and <= Key.Z => key.ToString(),
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => key.ToString(),
            >= Key.F1 and <= Key.F24 => key.ToString(),
            Key.Space => "Space",
            Key.Enter => "Enter",
            Key.Escape => "Escape",
            Key.Tab => "Tab",
            Key.Back => "Backspace",
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            _ => null
        };

        if (name is null)
        {
            return null;
        }

        parts.Add(name);
        return string.Join("+", parts);
    }

    private static Key ParseKey(string text)
    {
        if (text.Length == 1 && char.IsLetterOrDigit(text[0]))
        {
            text = char.ToUpperInvariant(text[0]) switch
            {
                >= 'A' and <= 'Z' => text.ToUpperInvariant(),
                _ => "D" + text
            };
        }

        return text switch
        {
            "Space" => Key.Space,
            "Enter" => Key.Enter,
            "Escape" or "Esc" => Key.Escape,
            "Tab" => Key.Tab,
            "Backspace" => Key.Back,
            "Delete" => Key.Delete,
            "Insert" => Key.Insert,
            "Home" => Key.Home,
            "End" => Key.End,
            "PageUp" => Key.PageUp,
            "PageDown" => Key.PageDown,
            "Up" => Key.Up,
            "Down" => Key.Down,
            "Left" => Key.Left,
            "Right" => Key.Right,
            _ => Enum.TryParse<Key>(text, ignoreCase: true, out var key) ? key : Key.None
        };
    }

    private static ModifierKeys ModifierKeysFromFlags(uint modifiers)
    {
        var result = ModifierKeys.None;
        if ((modifiers & 0x0002) != 0) result |= ModifierKeys.Control;
        if ((modifiers & 0x0001) != 0) result |= ModifierKeys.Alt;
        if ((modifiers & 0x0004) != 0) result |= ModifierKeys.Shift;
        if ((modifiers & 0x0008) != 0) result |= ModifierKeys.Windows;
        return result;
    }
}

/// <summary>
/// Configurable global hotkeys for the vocabulary module. Registration is
/// isolated from scene hotkeys and can be reloaded without restarting.
/// </summary>
public sealed class ShortcutService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private readonly DiagnosticLogger _logger;
    private readonly HwndSource _source;
    private readonly Dictionary<int, string> _registered = new();
    private ShortcutSettings _settings = ShortcutSettings.Default;
    private bool _moduleActive;
    private bool _disposed;
    private int _nextId = 0x6200;

    public ShortcutService(DiagnosticLogger logger)
    {
        _logger = logger;
        var parameters = new HwndSourceParameters("DisplayHubShortcutSettings")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3)
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public event EventHandler<string>? ActionPressed;
    public IReadOnlyList<string> Errors { get; private set; } = Array.Empty<string>();
    public bool IsDisposed => _disposed;

    /// <summary>
    /// Maimemo shortcuts are registered only while its scene is active.
    /// </summary>
    public void SetModuleActive(bool active)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => SetModuleActive(active)));
            return;
        }

        if (_moduleActive == active)
        {
            return;
        }

        _moduleActive = active;
        _logger.Info("shortcut_state", new Dictionary<string, string?>
        {
            ["status"] = active ? "active" : "inactive"
        });
        if (active)
        {
            Apply(_settings);
        }
        else
        {
            // Navigation shortcuts stay available, but all study shortcuts are
            // removed as soon as the Maimemo scene is left.
            Apply(_settings);
        }
    }

    /// <summary>
    /// Temporarily releases every shortcut while the settings window is open.
    /// No study shortcut can reach the hardware until Apply runs again.
    /// </summary>
    public void Suspend() => UnregisterAll();

    public IReadOnlyList<string> Apply(ShortcutSettings settings)
    {
        _settings = settings;
        var errors = new List<string>();
        var definitions = new (string Action, string Label, string Text, bool Global)[]
        {
            ("reveal", "显示答案", settings.Reveal, false),
            ("know", "认识", settings.Know, false),
            ("vague", "模糊", settings.Vague, false),
            ("forget", "忘记", settings.Forget, false),
            ("familiar", "熟知", settings.Familiar, false),
            ("previous", "上一个单词", settings.Previous, false),
            ("open", "打开网页后台", settings.EnterMaimemo, true),
            ("close", "关闭网页后台", settings.Exit, true)
        };

        var parsed = new List<(ShortcutBinding Binding, string Label, bool Global)>();
        var used = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (action, label, text, global) in definitions)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (!ShortcutBinding.TryParse(action, text, out var binding, out var error) ||
                binding is null)
            {
                errors.Add($"{label}：{error}");
                continue;
            }

            if (used.TryGetValue(binding.Display, out var existingLabel))
            {
                errors.Add($"{label}：{binding.Display} 与「{existingLabel}」重复");
                continue;
            }

            used[binding.Display] = label;
            parsed.Add((binding, label, global));
        }

        // Do not destroy the current working hotkeys when the edited form is
        // invalid or has a duplicate. The user can correct the form and retry.
        if (errors.Count > 0)
        {
            Errors = errors;
            LogErrors(errors);
            return errors;
        }

        UnregisterAll();
        foreach (var (binding, label, global) in parsed)
        {
            if (!global && !_moduleActive)
            {
                continue;
            }

            var id = _nextId++;
            if (!RegisterHotKey(
                    _source.Handle,
                    id,
                    binding.Modifiers | ModNoRepeat,
                    binding.VirtualKey))
            {
                errors.Add($"{label}：{binding.Display} 已被其他程序占用 ({Marshal.GetLastWin32Error()})");
                continue;
            }

            _registered[id] = binding.Action;
        }

        Errors = errors;
        LogErrors(errors);
        return errors;
    }

    private void LogErrors(IReadOnlyList<string> errors)
    {
        foreach (var error in errors)
        {
            _logger.Error("shortcut_failed", new Dictionary<string, string?>
            {
                ["status"] = error
            });
        }
    }

    private IntPtr WndProc(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (message == WmHotkey && _registered.TryGetValue(wParam.ToInt32(), out var action))
        {
            ActionPressed?.Invoke(this, action);
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered.Keys)
        {
            UnregisterHotKey(_source.Handle, id);
        }

        _registered.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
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
