using System.Text.Json;
using CodexBridge.Bridge;
using CodexBridge.Scenes;
using CodexBridge.Services;

namespace CodexBridge.Modules.Maimemo;

/// <summary>
/// Maimemo web-study module. It owns the hidden WebView2 and its polling loop;
/// the rest of the app only knows it as an IDisplayModule.
/// </summary>
public sealed class MaimemoModule : IDisplayModule
{
    private readonly MaimemoWebHost _web;
    private readonly SerialDeviceBridge? _serial;
    private readonly DiagnosticLogger _logger;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private CancellationTokenSource? _lifetime;
    private Task? _pollTask;
    private string _lastFingerprint = string.Empty;
    private string _currentWord = string.Empty;
    private string _sessionRating = string.Empty;
    private string _sessionRatedWord = string.Empty;
    private DateTime _sessionRatingDate = DateTime.MinValue;
    private string _dotRating = string.Empty;
    private string _dotWord = string.Empty;
    private string _currentPhase = "loading";
    private uint _sequence;
    private bool _active;
    private bool _placeholderSent;
    private int _forceSend;

    public MaimemoModule(SerialDeviceBridge? serial, DiagnosticLogger logger)
    {
        _serial = serial;
        _logger = logger;
        _web = new MaimemoWebHost(logger);
        if (_serial is not null)
        {
            _serial.Connected += OnSerialConnected;
        }
    }

    private void OnSerialConnected(object? sender, EventArgs e)
    {
        // A card transfer can be interrupted by a USB re-enumeration. Force
        // the next poll to resend the complete image instead of leaving the
        // device on the loading placeholder.
        Interlocked.Exchange(ref _forceSend, 1);
    }

    public string Id => "maimemo";
    public string DisplayName => "墨墨背单词";
    public bool IsWebRunning => _web.IsRunning;
    public bool IsManualWindowVisible => _web.IsManuallyVisible;

    public void SetMuted(bool muted) => _web.SetMuted(muted);
    public ScenePacket Placeholder => new(
        "maimemo",
        "STUDY",
        Status: "online",
        Footer: "墨墨背单词");

    public void ShowManualWindow()
    {
        _web.ShowForManual();
    }

    public void HideManualWindow()
    {
        _web.HideForManual();
    }

    public async Task ActivateAsync(CancellationToken cancellationToken)
    {
        if (_active)
        {
            return;
        }

        _active = true;
        _currentPhase = "loading";
        _sessionRating = string.Empty;
        _sessionRatedWord = string.Empty;
        _sessionRatingDate = DateTime.MinValue;
        _dotRating = string.Empty;
        _dotWord = string.Empty;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!_web.IsRunning)
        {
            await _web.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        _pollTask = Task.Run(() => PollAsync(_lifetime.Token), CancellationToken.None);
    }

    public async Task DeactivateAsync()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        _lifetime?.Cancel();
        try
        {
            if (_pollTask is not null)
            {
                await _pollTask.ConfigureAwait(false);
            }
        }
        catch
        {
        }

        _pollTask = null;
        _lifetime?.Dispose();
        _lifetime = null;
        _lastFingerprint = string.Empty;
        _placeholderSent = false;
        _currentPhase = "loading";
        _sessionRating = string.Empty;
        _sessionRatedWord = string.Empty;
        _sessionRatingDate = DateTime.MinValue;
        _dotRating = string.Empty;
        _dotWord = string.Empty;
        await _web.StopAsync().ConfigureAwait(false);
    }

    public async ValueTask HandleDeviceKeyAsync(string key, CancellationToken cancellationToken)
    {
        if (!_active)
        {
            return;
        }

        if (key == "familiar")
        {
            if (!string.Equals(_currentPhase, "answer", StringComparison.OrdinalIgnoreCase))
            {
                await _web.PerformStudyActionAsync("reveal").ConfigureAwait(false);
                await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            }

            _sessionRating = "familiar";
            _sessionRatedWord = _currentWord;
            _sessionRatingDate = DateTime.Today;
            _dotRating = string.Empty;
            _dotWord = string.Empty;
            await _web.PressFamiliarAsync().ConfigureAwait(false);
            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            await SendCardAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (key == "previous")
        {
            var moved = await _web.TryPreviousWordAsync().ConfigureAwait(false);
            if (moved)
            {
                await Task.Delay(300, cancellationToken).ConfigureAwait(false);
                // A returned word should be shown with its definition expanded.
                await _web.PerformStudyActionAsync("reveal").ConfigureAwait(false);
                await Task.Delay(220, cancellationToken).ConfigureAwait(false);
                _dotRating = _sessionRatingDate.Date == DateTime.Today
                    ? _sessionRating
                    : string.Empty;
                _dotWord = _sessionRatedWord;
            }
            else
            {
                _dotRating = string.Empty;
                _dotWord = string.Empty;
            }

            await SendCardAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (key is "know" or "vague" or "forget")
        {
            if (!string.Equals(_currentPhase, "answer", StringComparison.OrdinalIgnoreCase))
            {
                // First press on a folded card only reveals the definition.
                // It must not rate the word or advance.
                _dotRating = string.Empty;
                _dotWord = string.Empty;
                await _web.PerformStudyActionAsync("reveal").ConfigureAwait(false);
                await Task.Delay(300, cancellationToken).ConfigureAwait(false);
                await SendCardAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            _sessionRating = key;
            _sessionRatedWord = _currentWord;
            _sessionRatingDate = DateTime.Today;
        }

        // The rating dot belongs only to a returned previous word, never to a
        // freshly advanced/new card.
        _dotRating = string.Empty;
        _dotWord = string.Empty;

        await _web.PerformStudyActionAsync(key).ConfigureAwait(false);
        await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        await SendCardAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                await SendCardAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.Error("module_failed", new Dictionary<string, string?>
                {
                    ["status"] = "maimemo:poll",
                    ["exceptionType"] = exception.GetType().Name
                });
            }
        }
    }

    private Task SendCardAsync(CancellationToken cancellationToken) =>
        SendCardAsync(cancellationToken, string.Empty, string.Empty);

    private async Task SendCardAsync(
        CancellationToken cancellationToken,
        string dotRating,
        string dotWord)
    {
        if (_serial?.IsOpen != true)
        {
            return;
        }

        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SendCardCoreAsync(cancellationToken, dotRating, dotWord)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task SendCardCoreAsync(
        CancellationToken cancellationToken,
        string dotRating,
        string dotWord)
    {
        var serial = _serial;
        if (serial is null)
        {
            return;
        }

        var raw = await _web.GetStudyCardAsync().ConfigureAwait(false);
        var json = JsonSerializer.Deserialize<string>(raw);
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        var card = MaimemoCardRenderer.Parse(json);
        if (string.IsNullOrWhiteSpace(card.Word))
        {
            return;
        }

        _currentWord = card.Word;
        _currentPhase = card.Phase;
        var effectiveRating =
            !string.IsNullOrWhiteSpace(_dotRating) &&
            _sessionRatingDate.Date == DateTime.Today &&
            string.Equals(card.Word, _dotWord, StringComparison.OrdinalIgnoreCase)
                ? _dotRating
                : string.Empty;
        var fingerprint =
            $"{card.Word}|{card.Phase}|{card.Progress}|{card.Definition}|{effectiveRating}";
        var force = Interlocked.Exchange(ref _forceSend, 0) == 1;
        if (!force && string.Equals(fingerprint, _lastFingerprint, StringComparison.Ordinal))
        {
            return;
        }

        if (!_placeholderSent)
        {
            await serial.PushJsonAsync(
                "{\"v\":2,\"op\":\"scene\",\"id\":\"maimemo\",\"p\":\"\"}",
                cancellationToken).ConfigureAwait(false);
            _placeholderSent = true;
        }

        var image = MaimemoCardRenderer.Render(
            card,
            string.Equals(effectiveRating, "familiar", StringComparison.OrdinalIgnoreCase));
        var dot = MaimemoCardRenderer.GetDotPosition(card.Progress);
        var sequence = ++_sequence;
        var imageOk = await serial.PushImageAsync(
            image,
            card.Phase,
            effectiveRating,
            dot.X,
            dot.Y,
            sequence,
            cancellationToken).ConfigureAwait(false);
        var selectOk = await serial.PushJsonAsync(
            "{\"v\":2,\"op\":\"select\",\"id\":\"maimemo\"}",
            cancellationToken).ConfigureAwait(false);

        if (imageOk && selectOk)
        {
            _lastFingerprint = fingerprint;
        }
        else
        {
            // Retry on the next poll after a partial transfer or reconnect.
            Interlocked.Exchange(ref _forceSend, 1);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_serial is not null)
        {
            _serial.Connected -= OnSerialConnected;
        }

        await DeactivateAsync().ConfigureAwait(false);
        _sendGate.Dispose();
        await _web.DisposeAsync().ConfigureAwait(false);
    }
}
