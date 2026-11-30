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
    private HwndSource? _source;
    private bool _manualMode;

    public ShortcutSettingsWindow(ShortcutSettingsStore store, ShortcutService service)
    {
        _store = store;
        _service = service;
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadSettings(_store.Load());
        foreach (var box in new[] { RevealBox, KnowBox, VagueBox, ForgetBox, PreviousBox, ExitBox, EnterBox })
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
            StatusText.Text = $"已录制：{text}";
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void OnShortcutGotFocus(object sender, RoutedEventArgs e)
    {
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
        foreach (var box in new[] { RevealBox, KnowBox, VagueBox, ForgetBox, PreviousBox, ExitBox, EnterBox })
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
        StatusText.Text = $"已录制：{text}";
        e.Handled = true;
    }

    private void LoadSettings(ShortcutSettings settings)
    {
        RevealBox.Text = settings.Reveal;
        KnowBox.Text = settings.Know;
        VagueBox.Text = settings.Vague;
        ForgetBox.Text = settings.Forget;
        PreviousBox.Text = settings.Previous;
        ExitBox.Text = settings.Exit;
        EnterBox.Text = settings.EnterMaimemo;
        StatusText.Text = "点击输入框后按下组合键。";
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var settings = new ShortcutSettings(
            RevealBox.Text.Trim(),
            KnowBox.Text.Trim(),
            VagueBox.Text.Trim(),
            ForgetBox.Text.Trim(),
            ExitBox.Text.Trim(),
            EnterBox.Text.Trim(),
            PreviousBox.Text.Trim());

        var errors = _service.Apply(settings);
        if (errors.Count > 0)
        {
            StatusText.Text = string.Join("；", errors);
            return;
        }

        _store.Save(settings);
        Close();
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
