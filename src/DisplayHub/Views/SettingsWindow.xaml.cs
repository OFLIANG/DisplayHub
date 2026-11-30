using System.Diagnostics;
using System.IO.Ports;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using TextBox = System.Windows.Controls.TextBox;
using CodexBridge.Bridge;
using CodexBridge.Providers;
using CodexBridge.Scenes;
using CodexBridge.Services;
using CodexBridge.Web;
using DeepSeekCost;

namespace CodexBridge.Views;

public partial class SettingsWindow : Window
{
    private readonly DeviceSettingsStore _settingsStore;
    private readonly HttpDeviceBridge _deviceBridge;
    private readonly BleDeviceBridge _bleBridge;
    private readonly RefreshCoordinator _coordinator;
    private readonly ScenePusher _scenePusher;
    private readonly WebControlServer _web;
    private readonly SerialDeviceBridge _serialBridge;
    private readonly CredentialStore _credentials;
    private readonly DeepSeekSceneProvider _deepSeek;
    private readonly ClockSceneProvider _clock;
    private readonly ShortcutSettingsStore _shortcutStore;
    private readonly ShortcutService _shortcutService;
    private readonly SceneLayoutStore _sceneLayoutStore;
    private readonly Action<SceneLayoutSettings> _sceneLayoutChanged;
    private readonly Action<bool>? _maimemoMuteChanged;
    private readonly FirmwareFlasher _firmwareFlasher = new();
    private readonly CancellationToken _applicationToken;
    private HwndSource? _shortcutSource;
    private TextBox? _lastEditedShortcutBox;
    private bool _manualShortcutMode;
    private bool _disposed;

    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;

    public SettingsWindow(
        DeviceSettingsStore settingsStore,
        HttpDeviceBridge deviceBridge,
        BleDeviceBridge bleBridge,
        RefreshCoordinator coordinator,
        ScenePusher scenePusher,
        WebControlServer web,
        SerialDeviceBridge serialBridge,
        CredentialStore credentials,
        DeepSeekSceneProvider deepSeek,
        ClockSceneProvider clock,
        ShortcutSettingsStore shortcutStore,
        ShortcutService shortcutService,
        SceneLayoutStore sceneLayoutStore,
        Action<SceneLayoutSettings> sceneLayoutChanged,
        Action<bool>? maimemoMuteChanged,
        CancellationToken applicationToken)
    {
        InitializeComponent();
        _settingsStore = settingsStore;
        _deviceBridge = deviceBridge;
        _bleBridge = bleBridge;
        _coordinator = coordinator;
        _scenePusher = scenePusher;
        _web = web;
        _serialBridge = serialBridge;
        _credentials = credentials;
        _deepSeek = deepSeek;
        _clock = clock;
        _shortcutStore = shortcutStore;
        _shortcutService = shortcutService;
        _sceneLayoutStore = sceneLayoutStore;
        _sceneLayoutChanged = sceneLayoutChanged;
        _maimemoMuteChanged = maimemoMuteChanged;
        _applicationToken = applicationToken;
        _bleBridge.ConnectionChanged += OnBleConnectionChanged;
        _shortcutService.Suspend();
        Loaded += OnSettingsLoaded;
        LoadCurrentSettings();
        LoadCredentialSettings();
        RefreshWebInfo();
        RefreshFlashPorts();
        UpdateBleStatus(_bleBridge.State);
        UpdateCodexStatus();
    }

    private void OnSettingsLoaded(object sender, RoutedEventArgs e)
    {
        for (var position = 1; position <= 5; position++)
        {
            foreach (var combo in new[]
                     {
                         ClockOrderCombo, SystemOrderCombo, DeepSeekOrderCombo,
                         CodexOrderCombo, MaimemoOrderCombo
                     })
            {
                combo.Items.Add(position);
            }
        }

        LoadSceneLayout();
        var shortcuts = _shortcutStore.Load();
        RevealBox.Text = shortcuts.Reveal;
        KnowBox.Text = shortcuts.Know;
        VagueBox.Text = shortcuts.Vague;
        ForgetBox.Text = shortcuts.Forget;
        FamiliarBox.Text = shortcuts.Familiar;
        PreviousBox.Text = shortcuts.Previous;
        EnterBox.Text = shortcuts.EnterMaimemo;
        ShortcutStatusText.Text = "点击输入框后按下组合键。";

        _shortcutSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _shortcutSource?.AddHook(ShortcutWndProc);
    }

    private void OnResetSceneLayoutClick(object sender, RoutedEventArgs e)
    {
        var defaults = SceneLayoutSettings.Default;
        SetSceneLayoutRow("clock", ClockOrderCombo, ClockSceneShortcutBox, defaults);
        SetSceneLayoutRow("system", SystemOrderCombo, SystemSceneShortcutBox, defaults);
        SetSceneLayoutRow("deepseek", DeepSeekOrderCombo, DeepSeekSceneShortcutBox, defaults);
        SetSceneLayoutRow("codex", CodexOrderCombo, CodexSceneShortcutBox, defaults);
        SetSceneLayoutRow("maimemo", MaimemoOrderCombo, MaimemoSceneShortcutBox, defaults);
        SceneLayoutStatusText.Text = "已恢复默认模块顺序和快捷键，点击「保存设置」生效。";
    }

    private void LoadSceneLayout()
    {
        var layout = _sceneLayoutStore.Load().Normalize();
        SetSceneLayoutRow("clock", ClockOrderCombo, ClockSceneShortcutBox, layout);
        SetSceneLayoutRow("system", SystemOrderCombo, SystemSceneShortcutBox, layout);
        SetSceneLayoutRow("deepseek", DeepSeekOrderCombo, DeepSeekSceneShortcutBox, layout);
        SetSceneLayoutRow("codex", CodexOrderCombo, CodexSceneShortcutBox, layout);
        SetSceneLayoutRow("maimemo", MaimemoOrderCombo, MaimemoSceneShortcutBox, layout);
        SceneLayoutStatusText.Text = "保存设置后立即应用。";
    }

    private static void SetSceneLayoutRow(
        string id,
        System.Windows.Controls.ComboBox orderCombo,
        TextBox shortcutBox,
        SceneLayoutSettings layout)
    {
        var position = layout.Order.FindIndex(scene =>
            string.Equals(scene, id, StringComparison.OrdinalIgnoreCase));
        orderCombo.SelectedItem = position >= 0 ? position + 1 : 1;
        shortcutBox.Text = layout.Shortcuts.TryGetValue(id, out var shortcut)
            ? shortcut
            : string.Empty;
    }

    private SceneLayoutSettings? BuildSceneLayout()
    {
        var rows = new[]
        {
            (Id: "clock", Combo: ClockOrderCombo, Box: ClockSceneShortcutBox),
            (Id: "system", Combo: SystemOrderCombo, Box: SystemSceneShortcutBox),
            (Id: "deepseek", Combo: DeepSeekOrderCombo, Box: DeepSeekSceneShortcutBox),
            (Id: "codex", Combo: CodexOrderCombo, Box: CodexSceneShortcutBox),
            (Id: "maimemo", Combo: MaimemoOrderCombo, Box: MaimemoSceneShortcutBox)
        };

        var positions = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row.Combo.SelectedItem is not int position || !positions.Add(position))
            {
                SceneLayoutStatusText.Text = "模块顺序必须互不重复，请重新选择。";
                return null;
            }
        }

        var shortcuts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var used = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var text = row.Box.Text.Trim();
            if (!ShortcutBinding.TryParse(row.Id, text, out var binding, out var error) ||
                binding is null)
            {
                SceneLayoutStatusText.Text = $"场景快捷键无效：{error}";
                return null;
            }

            if (used.TryGetValue(binding.Display, out var existing))
            {
                SceneLayoutStatusText.Text = $"场景快捷键重复：{binding.Display} 与 {existing}";
                return null;
            }

            used[binding.Display] = row.Id;
            shortcuts[row.Id] = binding.Display;
        }

        var order = rows
            .OrderBy(row => (int)row.Combo.SelectedItem!)
            .Select(row => row.Id)
            .ToList();
        return new SceneLayoutSettings(order, shortcuts);
    }

    private IntPtr ShortcutWndProc(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (_manualShortcutMode ||
            message is not (WmKeyDown or WmSysKeyDown) ||
            Keyboard.FocusedElement is not TextBox box ||
            !IsShortcutBox(box))
        {
            return IntPtr.Zero;
        }

        var key = KeyInterop.KeyFromVirtualKey(wParam.ToInt32());
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            ShortcutStatusText.Text = "继续按主键…";
            handled = true;
            return IntPtr.Zero;
        }

        var text = ShortcutBinding.Format(key, Keyboard.Modifiers);
        if (string.IsNullOrWhiteSpace(text))
        {
            ShortcutStatusText.Text = $"无法识别：{key}";
            handled = true;
            return IntPtr.Zero;
        }

        box.Text = text;
        _lastEditedShortcutBox = box;
        ShortcutStatusText.Text = $"已录制：{text}";
        handled = true;
        return IntPtr.Zero;
    }

    private bool IsShortcutBox(TextBox box) =>
        ReferenceEquals(box, RevealBox) ||
        ReferenceEquals(box, KnowBox) ||
        ReferenceEquals(box, VagueBox) ||
        ReferenceEquals(box, ForgetBox) ||
        ReferenceEquals(box, FamiliarBox) ||
        ReferenceEquals(box, PreviousBox) ||
        ReferenceEquals(box, EnterBox);

    private void OnShortcutFieldGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            _lastEditedShortcutBox = box;
            if (!_manualShortcutMode)
            {
                ShortcutStatusText.Text = "现在按下组合键。";
            }
        }
    }

    private void OnManualShortcutChanged(object sender, RoutedEventArgs e)
    {
        _manualShortcutMode = ManualShortcutCheckBox.IsChecked == true;
        foreach (var box in new[]
                 {
                     RevealBox, KnowBox, VagueBox, ForgetBox,
                     FamiliarBox, PreviousBox, EnterBox
                 })
        {
            box.IsReadOnly = !_manualShortcutMode;
            box.Cursor = _manualShortcutMode
                ? System.Windows.Input.Cursors.IBeam
                : System.Windows.Input.Cursors.Hand;
        }

        ShortcutStatusText.Text = _manualShortcutMode
            ? "手动输入模式：直接输入组合键文本。"
            : "按键录制模式：点击输入框后按下组合键。";
    }

    private TransportMode SelectedTransport => TransportCombo.SelectedIndex switch
    {
        1 => TransportMode.SerialOnly,
        2 => TransportMode.BleOnly,
        3 => TransportMode.HttpOnly,
        _ => TransportMode.HttpAndBle
    };

    private void LoadCurrentSettings()
    {
        var settings = _settingsStore.Load();
        IpTextBox.Text = settings.IpAddress;
        AutoPushCheckBox.IsChecked = settings.AutoPush;
        StartWithWindowsCheckBox.IsChecked = StartupRegistration.IsEnabled();
        RotationCombo.SelectedIndex = Math.Clamp(settings.Rotation, 0, 3);
        MirrorXCheckBox.IsChecked = settings.MirrorX;
        MirrorYCheckBox.IsChecked = settings.MirrorY;
        ThemeCombo.SelectedIndex = string.Equals(
            settings.Theme,
            "black",
            StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        ClockModeCombo.SelectedIndex = settings.ClockMode switch
        {
            "flip" => 1,
            "analog" => 2,
            _ => 0
        };
        MaimemoMuteCheckBox.IsChecked = settings.MaimemoMuted;
        TransportCombo.SelectedIndex = settings.Transport switch
        {
            TransportMode.SerialOnly => 1,
            TransportMode.BleOnly => 2,
            TransportMode.HttpOnly => 3,
            _ => 0
        };
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        var transport = SelectedTransport;
        var ip = IpTextBox.Text.Trim();

        // Testing never persists settings: a half-edited form must not
        // overwrite the last working configuration.
        if (transport == TransportMode.SerialOnly)
        {
            TestResultText.Text = _serialBridge.IsOpen
                ? $"USB 串口已连接：{_serialBridge.PortName}"
                : "USB 串口尚未连接";
            return;
        }

        if (transport == TransportMode.BleOnly)
        {
            TestResultText.Text = _bleBridge.State == BleConnectionState.Connected
                ? "BLE 连接正常"
                : $"BLE 尚未连接（当前：{BleStateText(_bleBridge.State)}）";
            return;
        }

        if (string.IsNullOrEmpty(ip))
        {
            TestResultText.Text = transport == TransportMode.HttpAndBle
                ? $"未设置 IP；BLE 当前：{BleStateText(_bleBridge.State)}"
                : "请先输入 IP 地址";
            return;
        }

        if (!DeviceAddress.TryNormalize(ip, out _, out var error))
        {
            TestResultText.Text = error;
            return;
        }

        TestResultText.Text = "测试中...";
        try
        {
            var result = await _deviceBridge.TestAsync(ip, _applicationToken)
                .ConfigureAwait(true);
            TestResultText.Text = result.Ok
                ? $"连接成功：{result.Message}"
                : $"连接失败：{result.Message}";
        }
        catch (OperationCanceledException)
        {
            TestResultText.Text = "测试已取消";
        }
        catch (Exception exception)
        {
            TestResultText.Text = $"连接失败：{exception.Message}";
        }
    }

    private async void OnPushNowClick(object sender, RoutedEventArgs e)
    {
        var transport = SelectedTransport;
        var ip = IpTextBox.Text.Trim();

        if (transport == TransportMode.HttpOnly && string.IsNullOrEmpty(ip))
        {
            TestResultText.Text = "请先输入 IP 地址";
            return;
        }

        if (!string.IsNullOrEmpty(ip) &&
            !DeviceAddress.TryNormalize(ip, out _, out var error))
        {
            TestResultText.Text = error;
            return;
        }

        TestResultText.Text = "正在刷新并推送...";
        try
        {
            await _coordinator.RefreshAsync(_applicationToken).ConfigureAwait(true);
            var current = _coordinator.CurrentState;
            var results = new List<string>();

            if (transport == TransportMode.SerialOnly)
            {
                results.Add(_serialBridge.IsOpen
                    ? $"USB 串口已连接：{_serialBridge.PortName}"
                    : "USB 串口尚未连接");
            }

            if (transport is TransportMode.BleOnly or TransportMode.HttpAndBle)
            {
                var pushed = await _bleBridge
                    .PushAsync(current, _applicationToken, force: true)
                    .ConfigureAwait(true);
                results.Add(pushed
                    ? "BLE 已推送"
                    : $"BLE 未推送（{BleStateText(_bleBridge.State)}）");
            }

            if (transport is TransportMode.HttpOnly or TransportMode.HttpAndBle)
            {
                if (string.IsNullOrEmpty(ip))
                {
                    results.Add("未设置 IP，HTTP 未推送");
                }
                else
                {
                    var pushed = await _deviceBridge
                        .PushAsync(
                            current,
                            _applicationToken,
                            addressOverride: ip,
                            force: true)
                        .ConfigureAwait(true);
                    results.Add(pushed ? "HTTP 已推送" : "HTTP 推送失败");
                }
            }

            TestResultText.Text = string.Join("；", results);
        }
        catch (OperationCanceledException)
        {
            TestResultText.Text = "推送已取消";
        }
        catch (Exception exception)
        {
            TestResultText.Text = $"推送失败：{exception.Message}";
        }
    }

    private void LoadCredentialSettings()
    {
        DeepSeekSourceCombo.SelectedIndex = _credentials.DeepSeekSource switch
        {
            "apiKey" => 1,
            "environment" => 2,
            "legacy" => 3,
            _ => 0
        };
        DeepSeekKeyBox.Clear();
        if (_credentials.DeepSeekSource == "legacy")
        {
            DeepSeekCredentialStatus.Text =
                "仅读取本机 %APPDATA%\\DeepSeekCost\\settings.json；该文件不会随软件分发，" +
                "其他电脑没有此文件，无法获取你的余额。";
            return;
        }

        DeepSeekCredentialStatus.Text = _credentials.HasDeepSeekKey
            ? $"已配置（{SourceLabel(_credentials.DeepSeekSource)}）。留空保存不会覆盖已保存的 Key。"
            : "未配置。其他用户必须输入自己的 DeepSeek API Key，软件不内置任何人的余额信息。";
    }

    private static string SourceLabel(string source) => source switch
    {
        "apiKey" => "手动 API Key",
        "environment" => "环境变量",
        "legacy" => "DeepSeekCost 旧配置",
        _ => "未启用"
    };

    private async void OnSaveCredentialsClick(object sender, RoutedEventArgs e)
    {
        var source = DeepSeekSourceCombo.SelectedIndex switch
        {
            1 => "apiKey",
            2 => "environment",
            3 => "legacy",
            _ => "none"
        };

        try
        {
            _credentials.SaveDeepSeek(
                source,
                source == "apiKey" ? DeepSeekKeyBox.Password : null);
            DeepSeekKeyBox.Clear();
            await _deepSeek.RefreshAsync(_applicationToken).ConfigureAwait(true);
            LoadCredentialSettings();
        }
        catch (Exception exception)
        {
            DeepSeekCredentialStatus.Text = $"保存失败：{exception.Message}";
        }
    }

    private async void OnClearCredentialsClick(object sender, RoutedEventArgs e)
    {
        _credentials.ClearDeepSeek();
        await _deepSeek.RefreshAsync(_applicationToken).ConfigureAwait(true);
        LoadCredentialSettings();
    }

    private async void OnTestDeepSeekClick(object sender, RoutedEventArgs e)
    {
        var key = _credentials.GetDeepSeekApiKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            DeepSeekCredentialStatus.Text = "没有可用的 DeepSeek Key，请先输入并保存。";
            return;
        }

        try
        {
            using var http = new HttpClient();
            var client = new DeepSeekBalanceClient(http);
            var snapshot = await client.GetAsync(key, "CNY", _applicationToken)
                .ConfigureAwait(true);
            DeepSeekCredentialStatus.Text =
                $"余额可用：{snapshot.Total:0.00} {snapshot.Currency}（{snapshot.CapturedAt:HH:mm:ss}）";
        }
        catch (Exception exception)
        {
            DeepSeekCredentialStatus.Text = $"测试失败：{exception.Message}";
        }
    }

    private void UpdateCodexStatus()
    {
        var state = _coordinator.CurrentState;
        var snapshot = state.Snapshot;
        CodexAccountStatus.Text = snapshot is null
            ? $"Codex：{state.Status}。请安装 Codex 并点击下方按钮登录 ChatGPT。"
            : snapshot.ShortWindow is null || snapshot.LongWindow is null
                ? $"Codex：{state.Status}（额度数据不完整）。"
                : $"Codex：已登录，5 小时剩余 {snapshot.ShortWindow.RemainingPercent:0}%，周剩余 {snapshot.LongWindow.RemainingPercent:0}%。";
    }

    private async void OnCodexLoginClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("codex", "login") { UseShellExecute = true });
            CodexAccountStatus.Text = "已打开 Codex 登录窗口；按提示在浏览器/设备码完成登录。";
            await Task.Delay(TimeSpan.FromSeconds(5), _applicationToken).ConfigureAwait(true);
            await _coordinator.RefreshAsync(_applicationToken).ConfigureAwait(true);
            UpdateCodexStatus();
        }
        catch (Exception exception)
        {
            CodexAccountStatus.Text = $"无法启动 Codex 登录：{exception.Message}";
        }
    }

    private void OnRefreshPortsClick(object sender, RoutedEventArgs e) => RefreshFlashPorts();

    private void RefreshFlashPorts()
    {
        var previous = FlashPortCombo.SelectedItem as string;
        var ports = SerialPort.GetPortNames().OrderBy(name => name).ToArray();
        FlashPortCombo.ItemsSource = ports;
        if (previous is not null && ports.Contains(previous, StringComparer.OrdinalIgnoreCase))
        {
            FlashPortCombo.SelectedItem = previous;
        }
        else if (ports.Length > 0)
        {
            FlashPortCombo.SelectedIndex = 0;
        }
    }

    private async void OnFlashClick(object sender, RoutedEventArgs e)
    {
        if (FlashPortCombo.SelectedItem is not string port || string.IsNullOrWhiteSpace(port))
        {
            FlashStatusText.Text = "没有可用的 COM 口，请先插好开发板并点击“刷新端口”。";
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            $"将向 {port} 烧录 DisplayHub 固件，覆盖板上现有程序。继续吗？",
            "烧录固件",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        FlashButton.IsEnabled = false;
        FlashLogText.Clear();
        FlashStatusText.Text = "正在烧录，请勿断开 USB...";
        try
        {
            await _serialBridge.PauseForFlashAsync().ConfigureAwait(true);
            var exitCode = await _firmwareFlasher.FlashAsync(
                port,
                line => FlashLogText.Dispatcher.BeginInvoke(new Action(() =>
                {
                    FlashLogText.AppendText(line + Environment.NewLine);
                    FlashLogText.ScrollToEnd();
                })),
                _applicationToken).ConfigureAwait(true);

            FlashStatusText.Text = exitCode == 0
                ? "烧录完成，开发板已复位。"
                : $"烧录失败，esptool 退出码 {exitCode}。";
        }
        catch (Exception exception)
        {
            FlashStatusText.Text = $"烧录失败：{exception.Message}";
        }
        finally
        {
            _serialBridge.ResumeAfterFlash();
            FlashButton.IsEnabled = true;
            await Task.Delay(1500, _applicationToken).ConfigureAwait(true);
            RefreshFlashPorts();
        }
    }

    private string CurrentWebUrl()
    {
        var lan = NetworkAddressHelper.GetLanAddress();
        return lan is null ? _web.LocalUrl : $"http://{lan}:{_web.Port}";
    }

    private void RefreshWebInfo()
    {
        var url = CurrentWebUrl();
        WebUrlText.Text = url;
        try
        {
            QrImage.Source = QrCodeHelper.Create(url);
        }
        catch (Exception exception)
        {
            WebHintText.Text = $"二维码生成失败：{exception.Message}";
            return;
        }

        WebHintText.Text = NetworkAddressHelper.GetLanAddress() is null
            ? "未找到局域网 IP；手机无法访问，请先连接 Wi-Fi/网线。"
            : "手机与电脑需在同一局域网；首次可能需要在 Windows 防火墙中放行 5090 端口。";
    }

    private async void OnOpenWebClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_web.IsRunning)
            {
                await _web.StartAsync(_applicationToken).ConfigureAwait(true);
            }

            var url = CurrentWebUrl();
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            RefreshWebInfo();
        }
        catch (Exception exception)
        {
            WebHintText.Text = $"启动网页失败：{exception.Message}";
        }
    }

    private string ResolveShortcutConflicts()
    {
        var entries = new[]
        {
            (Box: RevealBox, Label: "显示答案"),
            (Box: KnowBox, Label: "认识"),
            (Box: VagueBox, Label: "模糊"),
            (Box: ForgetBox, Label: "忘记"),
            (Box: FamiliarBox, Label: "熟知"),
            (Box: PreviousBox, Label: "上一个单词"),
            (Box: EnterBox, Label: "打开/关闭网页后台")
        };

        var groups = new Dictionary<string, List<(TextBox Box, string Label)>>(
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
            var winner = _lastEditedShortcutBox is not null &&
                         group.Any(item => ReferenceEquals(item.Box, _lastEditedShortcutBox))
                ? group.First(item => ReferenceEquals(item.Box, _lastEditedShortcutBox))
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

    private void OnRefreshQrClick(object sender, RoutedEventArgs e) => RefreshWebInfo();

    private async void OnShowHardwareAboutClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await _scenePusher
                .SelectSceneAsync("about", _applicationToken)
                .ConfigureAwait(true);
            TestResultText.Text = "已请求硬件显示关于页。";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            TestResultText.Text = $"显示失败：{exception.Message}";
        }
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        var result = System.Windows.MessageBox.Show(
            this,
            "恢复连接、显示和墨墨静音的默认值？\n快捷键请在「墨墨背单词」页单独恢复。",
            "恢复默认设置",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);
        if (result != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        var defaults = DeviceSettings.Default;
        IpTextBox.Text = defaults.IpAddress;
        AutoPushCheckBox.IsChecked = defaults.AutoPush;
        StartWithWindowsCheckBox.IsChecked = false;
        TransportCombo.SelectedIndex = 0;
        RotationCombo.SelectedIndex = Math.Clamp(defaults.Rotation, 0, 3);
        MirrorXCheckBox.IsChecked = defaults.MirrorX;
        MirrorYCheckBox.IsChecked = defaults.MirrorY;
        ThemeCombo.SelectedIndex = 0;
        ClockModeCombo.SelectedIndex = 0;
        MaimemoMuteCheckBox.IsChecked = defaults.MaimemoMuted;
        TestResultText.Text = "已填入默认值，点击「保存设置」生效。";
    }

    private void OnResetShortcutsClick(object sender, RoutedEventArgs e)
    {
        var defaults = ShortcutSettings.Default;
        RevealBox.Text = defaults.Reveal;
        KnowBox.Text = defaults.Know;
        VagueBox.Text = defaults.Vague;
        ForgetBox.Text = defaults.Forget;
        FamiliarBox.Text = defaults.Familiar;
        PreviousBox.Text = defaults.Previous;
        EnterBox.Text = defaults.EnterMaimemo;
        ShortcutStatusText.Text = "已恢复默认快捷键，点击「保存设置」生效。";
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var sceneLayout = BuildSceneLayout();
        if (sceneLayout is null)
        {
            return;
        }

        var conflictMessage = ResolveShortcutConflicts();
        var shortcutSettings = new ShortcutSettings(
            RevealBox.Text.Trim(),
            KnowBox.Text.Trim(),
            VagueBox.Text.Trim(),
            ForgetBox.Text.Trim(),
            string.Empty,
            EnterBox.Text.Trim(),
            PreviousBox.Text.Trim(),
            FamiliarBox.Text.Trim());
        var shortcutErrors = _shortcutService.Apply(shortcutSettings);
        if (shortcutErrors.Count > 0)
        {
            ShortcutStatusText.Text = string.Join("；", shortcutErrors);
            return;
        }

        _shortcutStore.Save(shortcutSettings);
        _shortcutService.Suspend();
        _sceneLayoutChanged(sceneLayout);
        SceneLayoutStatusText.Text = "模块顺序与场景快捷键已应用。";
        ShortcutStatusText.Text = string.IsNullOrWhiteSpace(conflictMessage)
            ? "快捷键已保存。"
            : conflictMessage;

        var transport = SelectedTransport;
        var ip = IpTextBox.Text.Trim();

        if (transport == TransportMode.HttpOnly && string.IsNullOrEmpty(ip))
        {
            TestResultText.Text = "仅 HTTP 模式必须填写 IP 地址";
            return;
        }

        if (!string.IsNullOrEmpty(ip) &&
            !DeviceAddress.TryNormalize(ip, out _, out var error))
        {
            TestResultText.Text = error;
            return;
        }

        try
        {
            var settings = new DeviceSettings(
                ip,
                AutoPushCheckBox.IsChecked == true,
                transport,
                Math.Clamp(RotationCombo.SelectedIndex, 0, 3),
                MirrorXCheckBox.IsChecked == true,
                MirrorYCheckBox.IsChecked == true,
                ThemeCombo.SelectedIndex == 1 ? "black" : "light",
                ClockModeCombo.SelectedIndex switch
                {
                    1 => "flip",
                    2 => "analog",
                    _ => "tech"
                },
                MaimemoMuteCheckBox.IsChecked == true);
            _settingsStore.Save(settings);
            _maimemoMuteChanged?.Invoke(settings.MaimemoMuted);
            _clock.Update();
            _deviceBridge.ReloadSettings();
            StartupRegistration.SetEnabled(StartWithWindowsCheckBox.IsChecked == true);
            await _scenePusher
                .PushDisplayAsync(settings, _applicationToken)
                .ConfigureAwait(true);
            await _scenePusher
                .PushThemeAsync(settings, _applicationToken)
                .ConfigureAwait(true);
            TestResultText.Text = transport == TransportMode.HttpAndBle && ip.Length == 0
                ? "设置已保存（未填 IP，仅 BLE 生效）"
                : "设置已保存";
        }
        catch (Exception exception)
        {
            TestResultText.Text = $"保存失败：{exception.Message}";
        }
    }

    private void OnBleConnectionChanged(object? sender, BleConnectionState state)
    {
        if (_disposed)
        {
            return;
        }
        Dispatcher.BeginInvoke(new Action(() => UpdateBleStatus(state)));
    }

    private void UpdateBleStatus(BleConnectionState state)
    {
        var serial = _serialBridge.IsOpen
            ? $"USB 串口：{_serialBridge.PortName}（已连接）"
            : "USB 串口：未连接";
        BleStatusText.Text = $"{serial}  ·  BLE：{BleStateText(state)}";
    }

    private static string BleStateText(BleConnectionState state) => state switch
    {
        BleConnectionState.Idle => "未启动",
        BleConnectionState.Scanning => "扫描中...",
        BleConnectionState.Connecting => "连接中...",
        BleConnectionState.Connected => "已连接",
        BleConnectionState.Disconnected => "未连接",
        BleConnectionState.NotFound => "未发现设备",
        BleConnectionState.ConnectFailed => "连接失败",
        BleConnectionState.Error => "错误",
        _ => "未知"
    };

    protected override void OnClosed(EventArgs e)
    {
        _disposed = true;
        _shortcutSource?.RemoveHook(ShortcutWndProc);
        _shortcutSource = null;
        if (!_shortcutService.IsDisposed)
        {
            // Restore the last saved set, whether the user saved or cancelled.
            _shortcutService.Apply(_shortcutStore.Load());
        }

        _bleBridge.ConnectionChanged -= OnBleConnectionChanged;
        base.OnClosed(e);
    }
}
