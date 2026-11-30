using CodexBridge.Bridge;
using CodexBridge.Models;
using CodexBridge.Scenes;

namespace CodexBridge.Tray;

public sealed class TrayIconService : IDisposable
{
    // NotifyIcon.Text is limited to 63 characters by WinForms.
    private const int MaximumTooltipLength = 63;

    private readonly TrayIconRenderer _renderer;
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.ContextMenuStrip _menu;
    private readonly System.Windows.Forms.ToolStripMenuItem _statusItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _sceneMenu;
    private readonly System.Windows.Forms.ToolStripMenuItem _refreshItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _webItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _settingsItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _shortcutItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _maimemoOpenItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _maimemoCloseItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _exitItem;
    private readonly Dictionary<string, System.Windows.Forms.ToolStripMenuItem> _sceneItems =
        new(StringComparer.OrdinalIgnoreCase);
    private System.Drawing.Icon? _currentIcon;
    private bool _commandsEnabled = true;
    private bool _disposed;
    private int? _lastRemaining;
    private BleConnectionState? _bleState;
    private string? _statusMessage;
    private string? _lastBalloonMessage;

    public TrayIconService(TrayIconRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        _renderer = renderer;
        _statusItem = new System.Windows.Forms.ToolStripMenuItem("状态：正在连接 Codex…")
        {
            Enabled = false
        };
        _refreshItem = new System.Windows.Forms.ToolStripMenuItem("立即刷新");
        _webItem = new System.Windows.Forms.ToolStripMenuItem("打开控制网页");
        _sceneMenu = new System.Windows.Forms.ToolStripMenuItem("显示内容");
        _settingsItem = new System.Windows.Forms.ToolStripMenuItem("DisplayHub 设置");
        _shortcutItem = new System.Windows.Forms.ToolStripMenuItem("快捷键设置");
        _maimemoOpenItem = new System.Windows.Forms.ToolStripMenuItem("打开墨墨网页后台");
        _maimemoCloseItem = new System.Windows.Forms.ToolStripMenuItem("关闭墨墨网页后台");
        _exitItem = new System.Windows.Forms.ToolStripMenuItem("退出");
        _menu = new System.Windows.Forms.ContextMenuStrip();
        _menu.Items.AddRange([
            _statusItem,
            _sceneMenu,
            new System.Windows.Forms.ToolStripSeparator(),
            _refreshItem,
            _webItem,
            _maimemoOpenItem,
            _maimemoCloseItem,
            _shortcutItem,
            _settingsItem,
            new System.Windows.Forms.ToolStripSeparator(),
            _exitItem]);
        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            ContextMenuStrip = _menu,
            Visible = false
        };

        _refreshItem.Click += OnRefresh;
        _webItem.Click += OnWeb;
        _maimemoOpenItem.Click += OnMaimemoOpen;
        _maimemoCloseItem.Click += OnMaimemoClose;
        _shortcutItem.Click += OnShortcuts;
        _settingsItem.Click += OnSettings;
        _exitItem.Click += OnExit;
        _notifyIcon.MouseClick += OnTrayMouseClick;
        UpdateCore(null);
    }

    public event EventHandler? RefreshRequested;
    public event EventHandler? WebRequested;
    public event EventHandler? MaimemoBackgroundOpenRequested;
    public event EventHandler? MaimemoBackgroundCloseRequested;
    public event EventHandler? ShortcutsRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler<string>? SceneSelected;

    public void SetScenes(IReadOnlyList<SceneDescriptor> scenes, string activeId)
    {
        ThrowIfDisposed();
        _sceneMenu.DropDownItems.Clear();
        _sceneItems.Clear();

        foreach (var scene in scenes)
        {
            var item = new System.Windows.Forms.ToolStripMenuItem(
                $"{scene.Title}    {scene.Shortcut}")
            {
                Tag = scene.Id,
                Checked = string.Equals(scene.Id, activeId, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += OnSceneClick;
            _sceneMenu.DropDownItems.Add(item);
            _sceneItems[scene.Id] = item;
        }
    }

    public void SetActiveScene(string activeId)
    {
        ThrowIfDisposed();
        foreach (var pair in _sceneItems)
        {
            pair.Value.Checked = string.Equals(
                pair.Key,
                activeId,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Show()
    {
        ThrowIfDisposed();
        _notifyIcon.Visible = true;
    }

    public void Update(MonitorState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ThrowIfDisposed();

        var value = state.Snapshot?.ShortWindow?.RemainingPercent;
        var remaining = value is null
            ? (int?)null
            : (int)Math.Clamp(Math.Round(value.Value, MidpointRounding.AwayFromZero), 0m, 100m);
        _lastRemaining = remaining;
        _statusMessage = state.UserMessage;
        _statusItem.Text = BuildStatusText(state);
        UpdateCore(remaining);
        TryShowBalloon(state);
    }

    public void UpdateBleStatus(BleConnectionState state)
    {
        ThrowIfDisposed();
        _bleState = state;
        UpdateCore(_lastRemaining);
    }

    public void SetCommandsEnabled(bool enabled)
    {
        ThrowIfDisposed();
        _commandsEnabled = enabled;
        _sceneMenu.Enabled = enabled;
        _refreshItem.Enabled = enabled;
        _shortcutItem.Enabled = enabled;
        _settingsItem.Enabled = enabled;
        _exitItem.Enabled = enabled;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _commandsEnabled = false;
        _notifyIcon.Visible = false;
        foreach (var item in _sceneItems.Values)
        {
            item.Click -= OnSceneClick;
        }
        _sceneItems.Clear();
        _refreshItem.Click -= OnRefresh;
        _webItem.Click -= OnWeb;
        _maimemoOpenItem.Click -= OnMaimemoOpen;
        _maimemoCloseItem.Click -= OnMaimemoClose;
        _shortcutItem.Click -= OnShortcuts;
        _settingsItem.Click -= OnSettings;
        _exitItem.Click -= OnExit;
        _notifyIcon.MouseClick -= OnTrayMouseClick;
        _notifyIcon.Icon = null;
        _currentIcon?.Dispose();
        _currentIcon = null;
        _menu.Dispose();
        _notifyIcon.Dispose();
        _renderer.Dispose();
    }

    private static string BuildStatusText(MonitorState state)
    {
        var message = state.UserMessage;
        if (string.IsNullOrWhiteSpace(message))
        {
            message = state.Status switch
            {
                MonitorStatus.Starting => "正在连接 Codex…",
                MonitorStatus.Online => "在线",
                MonitorStatus.Stale => "数据可能已过期",
                MonitorStatus.NotInstalled => "未检测到 Codex",
                MonitorStatus.SignedOut => "Codex 未登录",
                MonitorStatus.Error => "读取失败",
                _ => "未知状态"
            };
        }

        return "状态：" + Trim(message, 60);
    }

    private void UpdateCore(int? remaining)
    {
        var next = _renderer.Render(remaining);
        var previous = _currentIcon;
        _currentIcon = next;
        _notifyIcon.Icon = next;
        _notifyIcon.Text = BuildTooltip(remaining);
        previous?.Dispose();
    }

    private string BuildTooltip(int? remaining)
    {
        var quota = remaining is null
            ? "暂无数据"
            : $"{remaining}%";
        var text = $"DisplayHub：{quota}";

        if (!string.IsNullOrWhiteSpace(_statusMessage))
        {
            text += $" | {_statusMessage}";
        }

        var ble = _bleState switch
        {
            BleConnectionState.Idle => "未启动",
            BleConnectionState.Scanning => "扫描中...",
            BleConnectionState.Connecting => "连接中...",
            BleConnectionState.Connected => "已连接",
            BleConnectionState.Disconnected => "未连接",
            BleConnectionState.NotFound => "未发现",
            BleConnectionState.ConnectFailed => "连接失败",
            BleConnectionState.Error => "错误",
            _ => null
        };
        if (ble is not null)
        {
            text += $" | BLE:{ble}";
        }

        return Trim(text, MaximumTooltipLength);
    }

    private void TryShowBalloon(MonitorState state)
    {
        if (!_notifyIcon.Visible ||
            string.IsNullOrWhiteSpace(state.UserMessage) ||
            state.Status is not (
                MonitorStatus.NotInstalled or
                MonitorStatus.SignedOut or
                MonitorStatus.Error))
        {
            return;
        }

        if (string.Equals(_lastBalloonMessage, state.UserMessage, StringComparison.Ordinal))
        {
            return;
        }

        _lastBalloonMessage = state.UserMessage;
        _notifyIcon.ShowBalloonTip(
            timeout: 5000,
            tipTitle: "DisplayHub",
            tipText: Trim(state.UserMessage, 200),
            tipIcon: System.Windows.Forms.ToolTipIcon.Warning);
    }

    private static string Trim(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..(maximumLength - 1)] + "…";

    private void OnRefresh(object? sender, EventArgs e)
    {
        if (_commandsEnabled && !_disposed)
        {
            RefreshRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnTrayMouseClick(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (e.Button == System.Windows.Forms.MouseButtons.Left &&
            _commandsEnabled &&
            !_disposed)
        {
            SettingsRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSettings(object? sender, EventArgs e)
    {
        if (_commandsEnabled && !_disposed)
        {
            SettingsRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnMaimemoOpen(object? sender, EventArgs e)
    {
        if (_commandsEnabled && !_disposed)
        {
            MaimemoBackgroundOpenRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnMaimemoClose(object? sender, EventArgs e)
    {
        if (_commandsEnabled && !_disposed)
        {
            MaimemoBackgroundCloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnShortcuts(object? sender, EventArgs e)
    {
        if (_commandsEnabled && !_disposed)
        {
            ShortcutsRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnWeb(object? sender, EventArgs e)
    {
        if (_commandsEnabled && !_disposed)
        {
            WebRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSceneClick(object? sender, EventArgs e)
    {
        if (_commandsEnabled &&
            !_disposed &&
            sender is System.Windows.Forms.ToolStripMenuItem { Tag: string id })
        {
            SceneSelected?.Invoke(this, id);
        }
    }

    private void OnExit(object? sender, EventArgs e)
    {
        if (_commandsEnabled && !_disposed)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
