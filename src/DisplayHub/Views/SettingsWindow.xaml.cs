using System.Diagnostics;
using System.IO.Ports;
using System.Net.Http;
using System.Threading;
using System.Windows;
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
    private readonly Action<bool>? _maimemoMuteChanged;
    private readonly FirmwareFlasher _firmwareFlasher = new();
    private readonly CancellationToken _applicationToken;
    private bool _disposed;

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
        _maimemoMuteChanged = maimemoMuteChanged;
        _applicationToken = applicationToken;
        _bleBridge.ConnectionChanged += OnBleConnectionChanged;
        LoadCurrentSettings();
        LoadCredentialSettings();
        RefreshWebInfo();
        RefreshFlashPorts();
        UpdateBleStatus(_bleBridge.State);
        UpdateCodexStatus();
    }

    private TransportMode SelectedTransport => TransportCombo.SelectedIndex switch
    {
        1 => TransportMode.HttpOnly,
        2 => TransportMode.BleOnly,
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
            TransportMode.HttpOnly => 1,
            TransportMode.BleOnly => 2,
            _ => 0
        };
    }

    private void OnOpenShortcutsClick(object sender, RoutedEventArgs e)
    {
        var window = new ShortcutSettingsWindow(_shortcutStore, _shortcutService)
        {
            Owner = this
        };
        window.ShowDialog();
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        var transport = SelectedTransport;
        var ip = IpTextBox.Text.Trim();

        // Testing never persists settings: a half-edited form must not
        // overwrite the last working configuration.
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

    private void OnRefreshQrClick(object sender, RoutedEventArgs e) => RefreshWebInfo();

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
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
        _bleBridge.ConnectionChanged -= OnBleConnectionChanged;
        base.OnClosed(e);
    }
}
