using System.Diagnostics;
using AutoEqualizer.Core.Personalization;
using AutoEqualizer.Services;

namespace AutoEqualizer.SoundDna;

/// <summary>
/// Hands-free background voice assistant triggered by Ctrl+Alt+S. Ducks music while recording,
/// transcribes locally with Whisper, applies a matching SoundSession, and shows a non-focus-stealing toast.
/// </summary>
internal sealed class QuickVoiceController : IDisposable
{
    private static readonly TimeSpan LongestTalk = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(5);

    private readonly AppState _state;
    private readonly AutoEqController _controller;
    private readonly VoiceInput _voice;
    private QuickToastWindow? _toast;
    private ListeningTurn? _turn;
    private bool _busy;
    private bool _disposed;

    public QuickVoiceController(AppState state, AutoEqController controller, VoiceInput? voice = null)
    {
        _state = state;
        _controller = controller;
        _voice = voice ?? new VoiceInput();
    }

    /// <summary>Starts listening, or stops early and transcribes if already listening.</summary>
    public void Toggle()
    {
        if (_disposed) return;
        if (_turn is { } active)
        {
            active.Stopped = true;
            return;
        }
        if (_busy || _controller.IsBusyForQuickVoice) return;
        _ = ListenAsync();
    }

    /// <summary>Shows a brief status toast when A/B bypass is toggled while the main window isn't active.</summary>
    public void ShowBypassToast(bool bypassed)
    {
        if (_disposed || _busy) return;
        if (bypassed)
            Toast().ShowToast(QuickToastKind.BypassOn, "Original sound (bypassed)", "Press Ctrl+Alt+B to resume", TimeSpan.FromMilliseconds(1800));
        else
            Toast().ShowToast(QuickToastKind.BypassOff, "AutoEqualizer active", _state.GenreName, TimeSpan.FromMilliseconds(1800));
    }

    private QuickToastWindow Toast() => _toast ??= new QuickToastWindow();

    private async Task ListenAsync()
    {
        _busy = true;
        using var turn = new ListeningTurn();
        _turn = turn;
        _state.QuickVoiceListening = true;
        _controller.SetListening(true);
        Toast().ShowToast(QuickToastKind.Listening, "Listening… say how you want it to sound", "Press Ctrl+Alt+S again to stop");

        IDisposable? microphone = null;
        string? problem = null;
        string text = "";

        try
        {
            var prepare = Task.Run(_voice.Prepare);
            microphone = await Task.Run(() => _voice.Open(turn.Hear, () => turn.Failed = true));
            var clock = Stopwatch.StartNew();
            while (!turn.Stopped && !turn.Failed && !turn.Finished
                   && clock.Elapsed < LongestTalk
                   && (turn.Heard || clock.Elapsed < LongestSilence))
            {
                await Task.Delay(60, turn.Token);
            }

            var device = microphone;
            microphone = null;
            await Task.Run(device.Dispose);
            turn.Token.ThrowIfCancellationRequested();

            _state.QuickVoiceListening = false;
            _controller.SetListening(false);
            await prepare;

            if (!turn.Heard)
            {
                problem = turn.Failed ? "The microphone stopped." : "Didn't hear anything.";
            }
            else
            {
                Toast().ShowToast(QuickToastKind.Thinking, "Thinking…");
                var samples = turn.Samples();
                text = await Task.Run(() => _voice.Transcribe(samples, turn.Token));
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
            _state.QuickVoiceListening = false;
            _controller.SetListening(false);
            _busy = false;
        }

        if (_disposed) return;

        if (problem is not null)
        {
            Toast().ShowToast(QuickToastKind.Warning, problem, null, TimeSpan.FromSeconds(2.8));
            return;
        }

        var (suggestion, feedback) = await Task.Run(() =>
        {
            var result = SoundAssistant.Suggest(text, out var message);
            return (result, message);
        });

        if (_disposed) return;

        if (suggestion is not null)
        {
            _controller.StartSession(new SoundSession(text, suggestion, 1));
            Toast().ShowToast(QuickToastKind.Success, $"Session on: {text}", suggestion.Description, TimeSpan.FromSeconds(3));
        }
        else
        {
            Toast().ShowToast(QuickToastKind.Warning, "Couldn't match that", feedback, TimeSpan.FromSeconds(3.2));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _turn?.Cancel();
        _turn = null;
        _state.QuickVoiceListening = false;
        _toast?.Close();
        _toast = null;
        _ = Task.Run(_voice.Dispose);
    }
}
