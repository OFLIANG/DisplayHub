using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using CodexBridge.Services;

namespace CodexBridge.Views;

public partial class ShortcutSettingsWindow : Window
{
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;

    private readonly ShortcutSettingsStore _store;
    private readonly ShortcutService _service;
    private System.Windows.Controls.TextBox? _captureBox;
    private System.Windows.Controls.TextBox? _lastEditedBox;
    private HwndSource? _source;
    private bool _manualMode;
    private bool _saved;

    public ShortcutSettingsWindow(ShortcutSettingsStore store, ShortcutService service)
    {
        _store = store;
        _service = service;
        InitializeComponent();
        _service.Suspend();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadSettings(_store.Load());
        foreach (var box in new[] { RevealBox, KnowBox, VagueBox, ForgetBox, FamiliarBox, PreviousBox, ExitBox, EnterBox })
        {
            box.PreviewMouseDown += (_, _) =>
            {
                if (_manualMode)
                {
                    return;
                }

                _captureBox = box;
                box.Focus();
                StatusText.Text = "现在按下组合键，例如 Ctrl+Alt+Space。";
            };
        }

        _captureBox = RevealBox;
        RevealBox.Focus();
        Keyboard.Focus(RevealBox);
        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _source?.AddHook(WndProc);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _source?.RemoveHook(WndProc);
        _source = null;
        if (!_saved && !_service.IsDisposed)
        {
            // Cancelling restores the last saved set, not the unsaved edits.
            _service.Apply(_store.Load());
        }
    }

    private IntPtr WndProc(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (_manualMode ||
            _captureBox is null ||
            message is not (WmKeyDown or WmSysKeyDown))
        {
            return IntPtr.Zero;
        }

        var key = KeyInterop.KeyFromVirtualKey(wParam.ToInt32());
        var text = ShortcutBinding.Format(key, Keyboard.Modifiers);
        if (!string.IsNullOrWhiteSpace(text))
        {
            _captureBox.Text = text;
            _lastEditedBox = _captureBox;
            StatusText.Text = $"已录制：{text}";
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void OnShortcutGotFocus(object sender, RoutedEventArgs e)
    {
        _lastEditedBox = sender as System.Windows.Controls.TextBox;
        if (_manualMode)
        {
            return;
        }

        _captureBox = sender as System.Windows.Controls.TextBox;
        StatusText.Text = "现在按下组合键，例如 Ctrl+Alt+Space。";
    }

    private void OnManualModeClick(object sender, RoutedEventArgs e)
    {
        _manualMode = !_manualMode;
        foreach (var box in new[] { RevealBox, KnowBox, VagueBox, ForgetBox, FamiliarBox, PreviousBox, ExitBox, EnterBox })
        {
            box.IsReadOnly = !_manualMode;
            box.Cursor = _manualMode ? System.Windows.Input.Cursors.IBeam : System.Windows.Input.Cursors.Hand;
        }

        _captureBox = null;
        ManualModeButton.Content = _manualMode ? "按键录制" : "手动输入";
        StatusText.Text = _manualMode
            ? "手动输入模式：直接输入组合键文本，例如 Ctrl+Alt+Space。"
            : "点击输入框后按下组合键即可录制。";
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_manualMode || _captureBox is null)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            StatusText.Text = "继续按主键…";
            e.Handled = true;
            return;
        }

        var text = ShortcutBinding.Format(key, Keyboard.Modifiers);
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = $"无法识别：按键 {key}，修饰键 {Keyboard.Modifiers}";
            e.Handled = true;
            return;
        }

        _captureBox.Text = text;
        _lastEditedBox = _captureBox;
        StatusText.Text = $"已录制：{text}";
        e.Handled = true;
    }

    private void LoadSettings(ShortcutSettings settings)
    {
        RevealBox.Text = settings.Reveal;
        KnowBox.Text = settings.Know;
        VagueBox.Text = settings.Vague;
        ForgetBox.Text = settings.Forget;
        FamiliarBox.Text = settings.Familiar;
        PreviousBox.Text = settings.Previous;
        ExitBox.Text = settings.Exit;
        EnterBox.Text = settings.EnterMaimemo;
        StatusText.Text = "点击输入框后按下组合键。";
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var conflictMessage = ResolveConflicts();
        var settings = new ShortcutSettings(
            RevealBox.Text.Trim(),
            KnowBox.Text.Trim(),
            VagueBox.Text.Trim(),
            ForgetBox.Text.Trim(),
            ExitBox.Text.Trim(),
            EnterBox.Text.Trim(),
            PreviousBox.Text.Trim(),
            FamiliarBox.Text.Trim());

        var errors = _service.Apply(settings);
        if (errors.Count > 0)
        {
            StatusText.Text = string.Join("；", errors);
            return;
        }

        _store.Save(settings);
        _saved = true;
        if (!string.IsNullOrWhiteSpace(conflictMessage))
        {
            System.Windows.MessageBox.Show(
                this,
                conflictMessage,
                "快捷键已移动",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        Close();
    }

    private string ResolveConflicts()
    {
        var entries = new[]
        {
            (Box: RevealBox, Label: "显示答案"),
            (Box: KnowBox, Label: "认识"),
            (Box: VagueBox, Label: "模糊"),
            (Box: ForgetBox, Label: "忘记"),
            (Box: FamiliarBox, Label: "熟知"),
            (Box: PreviousBox, Label: "上一个单词"),
            (Box: ExitBox, Label: "关闭网页后台"),
            (Box: EnterBox, Label: "打开网页后台")
        };

        var groups = new Dictionary<string, List<(System.Windows.Controls.TextBox Box, string Label)>>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var text = entry.Box.Text.Trim();
            if (string.IsNullOrWhiteSpace(text) ||
                !ShortcutBinding.TryParse("check", text, out var binding, out _) ||
                binding is null)
            {
                continue;
            }

            if (!groups.TryGetValue(binding.Display, out var group))
            {
                group = [];
                groups[binding.Display] = group;
            }

            group.Add((entry.Box, entry.Label));
        }

        var messages = new List<string>();
        foreach (var pair in groups.Where(pair => pair.Value.Count > 1))
        {
            var group = pair.Value;
            var winner = _lastEditedBox is not null &&
                         group.Any(item => ReferenceEquals(item.Box, _lastEditedBox))
                ? group.First(item => ReferenceEquals(item.Box, _lastEditedBox))
                : group[^1];

            foreach (var item in group)
            {
                if (ReferenceEquals(item.Box, winner.Box))
                {
                    continue;
                }

                item.Box.Text = string.Empty;
                messages.Add($"「{pair.Key}」已移到「{winner.Label}」，「{item.Label}」需要重新设置");
            }
        }

        return string.Join("；", messages);
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        LoadSettings(ShortcutSettings.Default);
        StatusText.Text = "已恢复默认值，点击保存后生效。";
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
