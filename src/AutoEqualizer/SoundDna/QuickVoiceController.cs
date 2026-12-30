using System.Diagnostics;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna;

/// <summary>
/// Hands-free background voice assistant triggered by Ctrl+Shift+F10. Ducks music while recording,
/// transcribes locally with Whisper, applies a matching SoundSession, and shows a non-focus-stealing toast.
/// </summary>
internal sealed class QuickVoiceController : IDisposable
{
    private static readonly TimeSpan LongestTalk = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(5);

    private readonly AppState _state;
    private readonly AutoEqController _controller;
    private VoiceInput? _voice;
    private readonly bool _showToasts;
    private QuickToastWindow? _toast;
    private ListeningTurn? _turn;
    private int _generation;
    private bool _enabled = true;
    private bool _recording;
    private bool _busy;
    private bool _disposed;

    public QuickVoiceController(AppState state, AutoEqController controller, VoiceInput? voice = null, bool showToasts = true)
    {
        _state = state;
        _controller = controller;
        _voice = voice;
        _showToasts = showToasts;
    }

    internal bool ToastVisible => _toast?.IsVisible == true;
    internal bool IsActive => _busy || _recording || _turn is not null;

    /// <summary>Enables or disables quick voice. Disabling cancels any active recording or transcription cleanly.</summary>
    public void SetEnabled(bool enabled)
    {
        if (_disposed || _enabled == enabled) return;
        _enabled = enabled;
        if (!enabled)
        {
            CancelActive();
            ReleaseVoice();
        }
    }

    /// <summary>Starts listening, or stops early and transcribes if already listening. Ignored while transcribing or busy.</summary>
    public void Toggle()
    {
        if (_disposed || !_enabled) return;
        if (_recording && _turn is { } active)
        {
            active.Stopped = true;
            return;
        }
        if (_state.InCall) ShowCallToast();
        if (_busy || _controller.IsBusyForQuickVoice) return;
        _ = ListenAsync();
    }

    /// <summary>Shows a brief status toast when A/B bypass is toggled while the main window isn't active.</summary>
    public void ShowBypassToast(bool bypassed)
    {
        if (_disposed || _busy) return;
        if (bypassed)
            ShowToast(QuickToastKind.BypassOn,
                _state.TrueBypass ? "True bypass (0 dB)" : "Original sound (level-matched)",
                "Press Ctrl+Shift+F9 to resume", TimeSpan.FromMilliseconds(1800));
        else
            ShowToast(QuickToastKind.BypassOff, "AutoEqualizer active", _state.GenreName, TimeSpan.FromMilliseconds(1800));
    }

    /// <summary>Explains why a shortcut did nothing: a call has paused the equalizer.</summary>
    public void ShowCallToast()
    {
        if (_disposed || _busy) return;
        ShowToast(QuickToastKind.Warning, "Equalizer paused for your call", "Try again when it ends", TimeSpan.FromSeconds(2.8));
    }

    private void ShowToast(QuickToastKind kind, string title, string? detail = null, TimeSpan? autoHide = null)
    {
        if (!_showToasts || _disposed) return;
        (_toast ??= new QuickToastWindow()).ShowToast(kind, title, detail, autoHide);
    }

    private void ReleaseVoice()
    {
        if (_voice is not { } voice) return;
        _voice = null;
        _ = Task.Run(voice.Dispose);
    }

    private void CancelActive()
    {
        _generation++;
        _turn?.Cancel();
        _recording = false;
        // Keep ownership until the microphone has actually closed.
        // An idle shortcut must never release the modal assistant's attenuation.
        _toast?.HideToast();
    }

    private bool OwnsResult(int generation, Guid? startOutputId) =>
        !_disposed && _enabled && generation == _generation
        && !_controller.IsBusyForQuickVoice
        && _state.Output.EndpointId == startOutputId;

    private async Task ListenAsync()
    {
        _busy = _controller.QuickVoiceActive = true;
        try
        {
            await RunTurnAsync(++_generation, _state.Output.EndpointId);
        }
        finally
        {
            _busy = _controller.QuickVoiceActive = false;
        }
    }

    private async Task RunTurnAsync(int generation, Guid? startOutputId)
    {
        var voice = _voice ??= new VoiceInput();
        _recording = true;
        using var turn = new ListeningTurn();
        _turn = turn;
        _state.QuickVoiceListening = true;
        _controller.SetListening(true);
        ShowToast(QuickToastKind.Listening, "Listening… say how you want it to sound", "Press Ctrl+Shift+F10 again to stop");

        IDisposable? microphone = null;
        string? problem = null;
        string text = "";

        try
        {
            var prepare = Task.Run(voice.Prepare, turn.Token);
            microphone = await Task.Run(() => voice.Open(turn.Hear, () => turn.Failed = true), turn.Token);
            var clock = Stopwatch.StartNew();
            while (!turn.Stopped && !turn.Failed && !turn.Finished
                   && !turn.Token.IsCancellationRequested
                   && clock.Elapsed < LongestTalk
                   && (turn.Heard || clock.Elapsed < LongestSilence))
            {
                await Task.Delay(60, turn.Token);
            }

            _recording = false;
            var device = microphone;
            microphone = null;
            await Task.Run(device.Dispose);
            turn.Token.ThrowIfCancellationRequested();

            if (generation != _generation || !_enabled) return;
            _state.QuickVoiceListening = false;
            _controller.SetListening(false);
            await prepare;

            if (!turn.Heard)
            {
                problem = turn.Failed ? "The microphone stopped." : "Didn't hear anything.";
            }
            else
            {
                ShowToast(QuickToastKind.Thinking, "Thinking…");
                var samples = turn.Samples();
                text = await Task.Run(() => voice.Transcribe(samples, turn.Token));
                turn.Token.ThrowIfCancellationRequested();
                text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (text.Length == 0) problem = "Didn't catch that. Try again.";
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Debug.WriteLine(ex.GetType()); // Never log spoken words.
            problem = turn.Length > 0
                ? "Voice isn't available on this PC."
                : ex is UnauthorizedAccessException
                    ? "Windows is blocking the microphone."
                    : "Couldn't open a microphone.";
        }
        finally
        {
            if (microphone != null) await Task.Run(microphone.Dispose);
            if (_turn == turn) _turn = null;
            _recording = false;
            if (_state.QuickVoiceListening)
            {
                _state.QuickVoiceListening = false;
                _controller.SetListening(false);
            }
        }

        if (!OwnsResult(generation, startOutputId))
        {
            if (generation == _generation) _toast?.HideToast();
            return;
        }

        if (problem is not null)
        {
            ShowToast(QuickToastKind.Warning, problem, null, TimeSpan.FromSeconds(2.8));
            return;
        }

        if (SongQuestion.Parse(text) is not null)
        {
            ShowToast(QuickToastKind.Warning, "Ask that in Sound Assistant", "Open AutoEqualizer to see why the song sounds that way", TimeSpan.FromSeconds(3.2));
            return;
        }

        var (suggestion, feedback) = await Task.Run(() =>
        {
            var result = SoundAssistant.Suggest(text, out var message);
            return (result, message);
        });

        if (!OwnsResult(generation, startOutputId))
        {
            if (generation == _generation) _toast?.HideToast();
            return;
        }

        if (suggestion is not null)
        {
            // Nobody chose an intensity here, so it uses what was learned but teaches nothing.
            var start = _controller.Usual.StartFor(suggestion, _controller.GenreInUse) ?? 100;
            _controller.StartSession(new SoundSession(text, suggestion, start / 100.0));
            ShowToast(QuickToastKind.Success, $"Session on: {text}",
                start < 100 ? $"{suggestion.Description}, at your usual {start}%" : suggestion.Description, TimeSpan.FromSeconds(3));
        }
        else
        {
            ShowToast(QuickToastKind.Warning, "Couldn't match that", feedback, TimeSpan.FromSeconds(3.2));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _generation++;
        _turn?.Cancel();
        _turn = null;
        _recording = false;
        _busy = false;
        if (_state.QuickVoiceListening)
        {
            _state.QuickVoiceListening = false;
            _controller.SetListening(false);
        }
        _toast?.Close();
        _toast = null;
        ReleaseVoice();
    }
}
