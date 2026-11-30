using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using CodexBridge.Services;

namespace CodexBridge.Modules.Maimemo;

/// <summary>
/// Background WebView2 host for the Maimemo web study page.
/// The window is only brought to the desktop when a login is required.
/// </summary>
public sealed class MaimemoWebHost : IAsyncDisposable
{
    private const string HomeUrl = "https://www.maimemo.com/";
    private readonly DiagnosticLogger _logger;
    private readonly string _userDataFolder;
    private readonly string _consentPath;
    private Window? _window;
    private WebView2? _webView;
    private DispatcherTimer? _pollTimer;
    private bool _started;
    private bool _loginVisible;
    private bool _manualVisible;
    private bool _muted = true;
    private bool _consentAccepted;
    private bool _autoAccepting;
    private string _lastUrl = string.Empty;
    private string _lastTitle = string.Empty;
    private bool _disposed;

    public MaimemoWebHost(DiagnosticLogger logger, string profileName = "MaimemoWebView2")
    {
        _logger = logger;
        _userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DisplayHub",
            profileName);
        _consentPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DisplayHub",
            "maimemo-web-consent.txt");
        _consentAccepted = File.Exists(_consentPath);
    }

    public bool IsRunning => _webView is not null;
    public bool IsVisible => _window?.IsVisible == true;
    public bool IsManuallyVisible => _manualVisible && _window?.IsVisible == true;
    public bool IsMuted => _muted;

    public void SetMuted(bool muted) => Invoke(() =>
    {
        _muted = muted;
        if (_webView?.CoreWebView2 is { } core)
        {
            core.IsMuted = muted;
        }
    });

    public string LastUrl => MaskUrl(_lastUrl);
    public string LastTitle => _lastTitle;

    public Task StartAsync(CancellationToken cancellationToken) =>
        InvokeAsync(() => StartCoreAsync(cancellationToken));

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        _started = true;
        Directory.CreateDirectory(_userDataFolder);

        _window = new Window
        {
            Width = 1,
            Height = 1,
            Left = -10000,
            Top = -10000,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowActivated = false,
            Title = "DisplayHub 澧ㄥⅷ"
        };

        _webView = new WebView2();
        _window.Content = _webView;
        _window.Closing += OnWindowClosing;
        _window.Show();

        var environment = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: _userDataFolder,
            options: null).ConfigureAwait(true);

        await _webView.EnsureCoreWebView2Async(environment).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();

        var core = _webView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.IsMuted = _muted;

        core.WebMessageReceived += OnWebMessageReceived;
        core.SourceChanged += OnSourceChanged;
        core.NavigationCompleted += OnNavigationCompleted;

        // The first run (or an expired login) is the only time the window is
        // shown. It can be hidden from the web test endpoint after login.
        ShowLoginWindow();
        core.Navigate(HomeUrl);
        StartPolling();
        _logger.Info("maimemo_web_started", new Dictionary<string, string?>
        {
            ["status"] = "starting"
        });
    }

    public void ShowLoginWindow() => Invoke(() => ShowLoginWindowCore());

    public void ShowForManual() => Invoke(() =>
    {
        _manualVisible = true;
        ShowLoginWindowCore();
    });

    public void HideForManual() => Invoke(() =>
    {
        _manualVisible = false;
        HideToBackgroundCore();
    });


    private void ShowLoginWindowCore()
    {
        if (_window is null)
        {
            return;
        }

        _loginVisible = true;
        _window.WindowStyle = WindowStyle.SingleBorderWindow;
        _window.ResizeMode = ResizeMode.CanResize;
        _window.ShowInTaskbar = true;
        _window.ShowActivated = true;
        _window.Width = 1040;
        _window.Height = 780;
        _window.Left = Math.Max(0, (SystemParameters.WorkArea.Width - _window.Width) / 2);
        _window.Top = Math.Max(0, (SystemParameters.WorkArea.Height - _window.Height) / 2);
        _window.Show();
        _window.Activate();
    }

    public void HideToBackground() => Invoke(() => HideToBackgroundCore());

    private void HideToBackgroundCore()
    {
        if (_window is null)
        {
            return;
        }

        _loginVisible = false;
        _window.Hide();
        _window.ShowInTaskbar = false;
        _window.WindowStyle = WindowStyle.None;
        _window.ResizeMode = ResizeMode.NoResize;
        _window.Width = 1;
        _window.Height = 1;
        _window.Left = -10000;
        _window.Top = -10000;
    }

    private void OnSourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        if (_webView?.CoreWebView2 is { } core)
        {
            _lastUrl = core.Source ?? string.Empty;
        }
    }

    private async void OnNavigationCompleted(
        object? sender,
        CoreWebView2NavigationCompletedEventArgs e)
    {
        try
        {
            if (_webView?.CoreWebView2 is not { } core)
            {
                return;
            }

            _lastTitle = core.DocumentTitle ?? string.Empty;
            _lastUrl = core.Source ?? string.Empty;

            if (IsStudyAppUrl(_lastUrl))
            {
                var text = await core.ExecuteScriptAsync(
                    "(document.body ? document.body.innerText : '')").ConfigureAwait(true);
                var bodyText = ParseJsonString(text);
                if (bodyText.Contains("网页版公测说明", StringComparison.OrdinalIgnoreCase))
                {
                    ShowLoginWindow();
                }
                else
                {
                    if (!_manualVisible)
                    {
                        HideToBackground();
                    }
                }

                _logger.Info("maimemo_navigation", new Dictionary<string, string?>
                {
                    ["status"] = "study-app"
                });
                return;
            }

            if (IsStudyUrl(_lastUrl))
            {
                // The outer page embeds the Taro study app in a cross-origin
                // iframe. Navigate the main WebView2 directly to that app so
                // its DOM is accessible for word/definition/action handling.
                await Task.Delay(500).ConfigureAwait(true);
                var frameResult = await core.ExecuteScriptAsync("""
                    (() => {
                      const frame = document.querySelector('iframe');
                      return frame ? frame.src : '';
                    })()
                    """).ConfigureAwait(true);
                var frameUrl = ParseJsonString(frameResult);
                if (frameUrl.Contains("tc-apis.maimemo.com/webstudy", StringComparison.OrdinalIgnoreCase))
                {
                    core.Navigate(frameUrl);
                    return;
                }
            }

            if (!IsStudyUrl(_lastUrl) &&
                _lastUrl.Contains("maimemo.com", StringComparison.OrdinalIgnoreCase))
            {
                // The marketing home page has a "开始学习" link. Enter the
                // actual study page automatically; if not logged in, the site
                // redirects to login and the window stays visible.
                await core.ExecuteScriptAsync("""
                    (() => {
                      const nodes = Array.from(document.querySelectorAll('a,button'));
                      const target = nodes.find(e => (e.innerText || '').trim() === '开始学习');
                      if (target) { target.click(); return 'clicked'; }
                      return 'not-found';
                    })()
                    """).ConfigureAwait(true);
            }

            var script = """
                (() => {
                  const text = document.body ? document.body.innerText : '';
                  const hasLogin = /鐧诲綍|鎵爜鐧诲綍|鎵嬫満鍙风櫥褰?.test(text);
                  const hasStudy = /寮€濮嬪涔爘浠婃棩瀛︿範|瀛︿範璁″垝|澶嶄範|鎴戠殑璇嶅簱/.test(text);
                  return JSON.stringify({
                    url: location.href,
                    title: document.title,
                    hasLogin,
                    hasStudy,
                    text: text.slice(0, 300)
                  });
                })()
                """;

            var result = await core.ExecuteScriptAsync(script);
            if (string.IsNullOrWhiteSpace(result) || result == "null")
            {
                return;
            }

            using var document = JsonDocument.Parse(result);
            var root = document.RootElement;
            _lastUrl = root.GetProperty("url").GetString() ?? _lastUrl;
            _lastTitle = root.GetProperty("title").GetString() ?? _lastTitle;
            var hasLogin = root.GetProperty("hasLogin").GetBoolean();
            var hasStudy = root.GetProperty("hasStudy").GetBoolean();

            // Only auto-hide after a real study-page marker is present. This
            // avoids hiding a still-logged-out marketing/login page.
            if (!hasLogin && hasStudy && _loginVisible)
            {
                HideToBackground();
                _logger.Info("maimemo_login_detected", new Dictionary<string, string?>
                {
                    ["status"] = "hidden"
                });
            }

            _logger.Info("maimemo_navigation", new Dictionary<string, string?>
            {
                ["status"] = hasLogin ? "login" : hasStudy ? "study" : "page"
            });
        }
        catch (Exception exception)
        {
            _logger.Error("maimemo_web_failed", new Dictionary<string, string?>
            {
                ["exceptionType"] = exception.GetType().Name
            });
        }
    }

    private static bool IsStudyUrl(string url) =>
        url.Contains("/home/web_study", StringComparison.OrdinalIgnoreCase) ||
        url.Contains("/study", StringComparison.OrdinalIgnoreCase);

    private static bool IsStudyAppUrl(string url) =>
        url.Contains("tc-apis.maimemo.com/webstudy", StringComparison.OrdinalIgnoreCase);

    private static string ParseJsonString(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<string>(value) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_manualVisible)
        {
            // Closing the visible background window only hides it; the module
            // still owns the synced page. The shortcut/tray close is explicit.
            e.Cancel = true;
            HideForManual();
        }
    }

    private void StartPolling()
    {
        _pollTimer?.Stop();
        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _pollTimer.Tick += OnPollTick;
        _pollTimer.Start();
    }

    private async void OnPollTick(object? sender, EventArgs e)
    {
        try
        {
            if (_webView?.CoreWebView2 is not { } core)
            {
                return;
            }

            var source = core.Source ?? string.Empty;
            if (!IsStudyAppUrl(source))
            {
                return;
            }

            var text = ParseJsonString(await core.ExecuteScriptAsync(
                "(document.body ? document.body.innerText : '')").ConfigureAwait(true));

            if (text.Contains("网页版公测说明", StringComparison.OrdinalIgnoreCase))
            {
                if (_consentAccepted)
                {
                    if (!_autoAccepting)
                    {
                        _autoAccepting = true;
                        await core.ExecuteScriptAsync("""
                            (() => {
                              const checkbox = document.querySelector('.index__checkbox');
                              if (checkbox) checkbox.click();
                              setTimeout(() => {
                                const button = document.querySelector('.index__action-btn');
                                if (button) button.click();
                              }, 300);
                              return 'auto-consent';
                            })()
                            """).ConfigureAwait(true);
                        _autoAccepting = false;
                    }
                }
                else if (!IsVisible)
                {
                    ShowLoginWindow();
                }

                return;
            }

            SaveConsentIfNeeded();
            if (_loginVisible && !_manualVisible)
            {
                HideToBackground();
            }
        }
        catch
        {
        }
    }

    private void SaveConsentIfNeeded()
    {
        if (_consentAccepted)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_consentPath)!);
            File.WriteAllText(_consentPath, DateTimeOffset.UtcNow.ToString("O"));
            _consentAccepted = true;
            _logger.Info("maimemo_login_detected", new Dictionary<string, string?>
            {
                ["status"] = "consent-saved"
            });
        }
        catch
        {
        }
    }

    private void StopPolling()
    {
        if (_pollTimer is null)
        {
            return;
        }

        _pollTimer.Stop();
        _pollTimer.Tick -= OnPollTick;
        _pollTimer = null;
    }

    private void OnWebMessageReceived(
        object? sender,
        CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            // Reserved for a future injected login-state beacon.
            var message = e.TryGetWebMessageAsString();
            if (message.Contains("logged-in", StringComparison.OrdinalIgnoreCase) &&
                !_manualVisible)
            {
                HideToBackground();
            }
        }
        catch
        {
        }
    }

    public Task StopAsync() => InvokeAsync(StopCoreAsync);

    private async Task StopCoreAsync()
    {
        if (_disposed)
        {
            return;
        }

        _started = false;
        _loginVisible = false;
        _manualVisible = false;
        StopPolling();

        try
        {
            if (_webView?.CoreWebView2 is { } core)
            {
                core.WebMessageReceived -= OnWebMessageReceived;
                core.SourceChanged -= OnSourceChanged;
                core.NavigationCompleted -= OnNavigationCompleted;
            }

            _webView?.Dispose();
        }
        catch
        {
        }

        _webView = null;

        try
        {
            _window?.Close();
        }
        catch
        {
        }

        _window = null;
        await Task.CompletedTask;
        _logger.Info("maimemo_web_stopped", new Dictionary<string, string?>
        {
            ["status"] = "stopped"
        });
    }

    public Task<string> GetDebugSnapshotAsync() =>
        InvokeAsync(async () =>
        {
            if (_webView?.CoreWebView2 is not { } core)
            {
                return "{}";
            }

            const string script = """
                (() => JSON.stringify({
                  url: location.href,
                  title: document.title,
                  text: (document.body ? document.body.innerText : '').slice(0, 8000),
                  html: (document.body ? document.body.innerHTML : '').slice(0, 8000),
                  ids: Array.from(document.querySelectorAll('[id]')).map(e => e.id).filter(Boolean).slice(0, 120),
                  classes: Array.from(document.querySelectorAll('[class]')).map(e => e.className).filter(Boolean).slice(0, 80)
                }))()
                """;
            return await core.ExecuteScriptAsync(script);
        });

    public Task<string> ExecuteScriptAsync(string script) =>
        InvokeAsync(async () =>
        {
            if (_webView?.CoreWebView2 is not { } core)
            {
                return "{}";
            }

            return await core.ExecuteScriptAsync(script);
        });

    public async Task PressFamiliarAsync()
    {
        await ExecuteScriptAsync("""
            (() => {
              const buttons = document.querySelectorAll('.rev-shortcut');
              for (const button of buttons) {
                if (button.id !== 'rev-top-menu') {
                  button.click();
                  return 'clicked';
                }
              }
              return 'noop';
            })()
            """).ConfigureAwait(false);
    }

    public async Task<bool> TryPreviousWordAsync()
    {
        var raw = await ExecuteScriptAsync("""
            (() => {
              const back = document.querySelector('.back');
              if (back) { back.click(); return 'clicked'; }
              return 'noop';
            })()
            """).ConfigureAwait(false);
        return string.Equals(
            JsonSerializer.Deserialize<string>(raw),
            "clicked",
            StringComparison.Ordinal);
    }

    public Task<string> GetStudyCardAsync() => ExecuteScriptAsync("""
        (() => {
          const text = el => {
            const node = document.querySelector(el);
            return node ? (node.innerText || '').trim() : '';
          };
          const phase = document.querySelector('.rev-recall-mask')
            ? 'prompt'
            : document.querySelector('.rev-resp-btns')
              ? 'answer'
              : 'loading';
          return JSON.stringify({
            phase,
            word: text('.spelling'),
            phonetic: text('.phonetic .phonetic'),
            body: (document.body ? document.body.innerText : '').slice(0, 6000)
          });
        })()
        """);

    public Task<string> PerformStudyActionAsync(string action) => ExecuteScriptAsync(
        action switch
        {
            "reveal" => "(() => { const e=document.querySelector('.rev-recall-mask'); if(e){e.click(); return 'reveal';} return 'noop'; })()",
            "know" => "(() => { const b=document.querySelectorAll('.rev-resp-btns taro-button-core'); if(b.length>0){b[0].click(); return 'know';} return 'noop'; })()",
            "vague" => "(() => { const b=document.querySelectorAll('.rev-resp-btns taro-button-core'); if(b.length>1){b[1].click(); return 'vague';} return 'noop'; })()",
            "forget" => "(() => { const b=document.querySelectorAll('.rev-resp-btns taro-button-core'); if(b.length>2){b[2].click(); return 'forget';} return 'noop'; })()",
            _ => "(() => 'noop')()"
        });

    private static string MaskUrl(string url)
    {
        var tokenIndex = url.IndexOf("token=", StringComparison.OrdinalIgnoreCase);
        if (tokenIndex < 0)
        {
            return url;
        }

        var valueStart = tokenIndex + 6;
        var valueEnd = url.IndexOfAny(['&', '#'], valueStart);
        if (valueEnd < 0)
        {
            valueEnd = url.Length;
        }

        return url[..valueStart] + "***" + url[valueEnd..];
    }

    private static void Invoke(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.Invoke(action);
    }

    private static Task InvokeAsync(Func<Task> action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            return action();
        }

        return dispatcher.InvokeAsync(action).Task.Unwrap();
    }

    private static Task<T> InvokeAsync<T>(Func<Task<T>> action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            return action();
        }

        return dispatcher.InvokeAsync(action).Task.Unwrap();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
        _disposed = true;
    }
}
