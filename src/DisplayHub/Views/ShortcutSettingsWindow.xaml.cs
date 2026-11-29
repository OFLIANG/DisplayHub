using System.Windows;
using System.Windows.Input;
using CodexBridge.Services;

namespace CodexBridge.Views;

public partial class ShortcutSettingsWindow : Window
{
    private readonly ShortcutSettingsStore _store;
    private readonly ShortcutService _service;

    public ShortcutSettingsWindow(ShortcutSettingsStore store, ShortcutService service)
    {
        _store = store;
        _service = service;
        InitializeComponent();
        Loaded += (_, _) => LoadSettings(_store.Load());
    }

    private void LoadSettings(ShortcutSettings settings)
    {
        RevealBox.Text = settings.Reveal;
        KnowBox.Text = settings.Know;
        VagueBox.Text = settings.Vague;
        ForgetBox.Text = settings.Forget;
        ExitBox.Text = settings.Exit;
        EnterBox.Text = settings.EnterMaimemo;
        StatusText.Text = "点击输入框后按下组合键。";
    }

    private void OnShortcutPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var text = ShortcutBinding.Format(key, Keyboard.Modifiers);
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = "请同时按下 Ctrl / Alt / Shift / Win 和主键。";
            return;
        }

        box.Text = text;
        StatusText.Text = $"已录制：{text}";
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var settings = new ShortcutSettings(
            RevealBox.Text.Trim(),
            KnowBox.Text.Trim(),
            VagueBox.Text.Trim(),
            ForgetBox.Text.Trim(),
            ExitBox.Text.Trim(),
            EnterBox.Text.Trim());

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
