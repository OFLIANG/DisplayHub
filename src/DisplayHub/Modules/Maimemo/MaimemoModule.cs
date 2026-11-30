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
    private string _feedbackLabel = string.Empty;
    private string _feedbackWord = string.Empty;
    private uint _sequence;
    private bool _active;
    private bool _placeholderSent;

    public MaimemoModule(SerialDeviceBridge? serial, DiagnosticLogger logger)
    {
        _serial = serial;
        _logger = logger;
        _web = new MaimemoWebHost(logger);
    }

    public string Id => "maimemo";
    public string DisplayName => "墨墨背单词";
    public ScenePacket Placeholder => new(
        "maimemo",
        "STUDY",
        Status: "online",
        Footer: "墨墨背单词");

    public async Task ActivateAsync(CancellationToken cancellationToken)
    {
        if (_active)
        {
            return;
        }

        _active = true;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await _web.StartAsync(cancellationToken).ConfigureAwait(false);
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
        await _web.StopAsync().ConfigureAwait(false);
    }

    public async ValueTask HandleDeviceKeyAsync(string key, CancellationToken cancellationToken)
    {
        if (!_active)
        {
            return;
        }

        if (key == "previous")
        {
            _feedbackWord = string.Empty;
            _feedbackLabel = "上一词";
            await _web.PreviousWordAsync().ConfigureAwait(false);
            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            await SendCardAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (key is "know" or "vague" or "forget")
        {
            _feedbackWord = _currentWord;
            _feedbackLabel = key switch
            {
                "know" => "认识",
                "vague" => "模糊",
                _ => "忘记"
            };
        }
        else if (key == "reveal")
        {
            _feedbackLabel = string.Empty;
            _feedbackWord = string.Empty;
        }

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

    private async Task SendCardAsync(CancellationToken cancellationToken)
    {
        if (_serial?.IsOpen != true)
        {
            return;
        }

        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SendCardCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task SendCardCoreAsync(CancellationToken cancellationToken)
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
        var fingerprint =
            $"{card.Word}|{card.Phase}|{card.Progress}|{card.Definition}|{_feedbackLabel}|{_feedbackWord}";
        if (string.Equals(fingerprint, _lastFingerprint, StringComparison.Ordinal))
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

        var image = MaimemoCardRenderer.Render(card, _feedbackLabel, _feedbackWord);
        var sequence = ++_sequence;
        var imageOk = await serial.PushImageAsync(
            image,
            card.Phase,
            sequence,
            cancellationToken).ConfigureAwait(false);
        var selectOk = await serial.PushJsonAsync(
            "{\"v\":2,\"op\":\"select\",\"id\":\"maimemo\"}",
            cancellationToken).ConfigureAwait(false);

        if (imageOk && selectOk)
        {
            _lastFingerprint = fingerprint;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DeactivateAsync().ConfigureAwait(false);
        _sendGate.Dispose();
        await _web.DisposeAsync().ConfigureAwait(false);
    }
}
