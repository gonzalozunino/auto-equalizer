using System.Diagnostics;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Listening;
#if COMPARISON_LOG
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;
#endif

namespace AutoEqualizer.Services;

/// <summary>
/// A log of every comparison, to check the loudness estimate on a real computer. Only in a build made with
/// -p:ComparisonLog=true, never in the one people get: without it, none of this is compiled in. docs/loudness-matching.md
/// explains the log. It has numbers only, no audio and no song names.
/// </summary>
public sealed partial class AutoEqController
{
    /// <summary>A passage opened. <paramref name="heardAt"/> is when its measurement was taken, or null without one.</summary>
    [Conditional("COMPARISON_LOG")]
    private void LogPassage(IPassage? passage, long? heardAt)
    {
#if COMPARISON_LOG
        (_loggedPassage, _loggedAt) = (passage, heardAt);
#endif
    }

    /// <summary>A side is about to play.</summary>
    [Conditional("COMPARISON_LOG")]
    private void LogSide((EqPreset Bands, ParametricEq? Filters, double Preamp) play, (EqPreset Bands, ParametricEq? Filters, double Preamp) other,
        IReadOnlyList<double>? song, double cut)
    {
#if COMPARISON_LOG
        try
        {
            _meters ??= new Meters(_playsSample ? "AutoEqualizer" : _player);
            WriteLog(_meters.Finish());
            double Change((EqPreset Bands, ParametricEq? Filters, double Preamp) side) => side.Bands.LoudnessWith(side.Filters, song) + side.Preamp;
            var estimate = song is null ? "typical" : _playsSample ? "sample"
                : _tone is not { } tone || tone.Source != _musicSource ? "song" : tone.Moved ? "passage+song" : "passage";
            WriteLog(new
            {
                row = "play", at = DateTime.Now, estimate,
                measuredSecondsAgo = _tone is null || _loggedAt is not { } taken ? (double?)null : Stopwatch.GetElapsedTime(taken).TotalSeconds,
                repeatsFrom = _loggedPassage?.Start?.TotalSeconds, playerAt = _media.Position()?.Position.TotalSeconds,
                bandsUsed = song, gains = play.Bands.Gains, filters = play.Filters?.Filters.Count ?? 0,
                preamp = play.Preamp - cut, cut, estimatedChange = Change(play) - cut, otherChange = Change(other),
            });
            _meters.Begin(play.Bands, play.Filters, play.Preamp - cut);
        }
        catch (Exception ex) { WriteLog(new { row = "error", ex.Message }); }
#endif
    }

    [Conditional("COMPARISON_LOG")]
    private void LogEnd()
    {
#if COMPARISON_LOG
        WriteLog(_meters?.Finish());
        _meters?.Dispose();
        (_meters, _loggedPassage) = (null, null);
#endif
    }

#if COMPARISON_LOG
    private IPassage? _loggedPassage;
    private long? _loggedAt;
    private Meters? _meters;

    private static void WriteLog(object? row)
    {
        if (row is null) return;
        try
        {
            var json = new JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "comparison-log.jsonl"), JsonSerializer.Serialize(row, json) + "\n");
        }
        catch (IOException) { }
    }

    /// <summary>Measures the music before the equalizer and the whole output after everything Windows does to it.</summary>
    private sealed class Meters : IDisposable
    {
        private sealed class Meter
        {
            private readonly object _gate = new();
            private SongListener? _side;
            private int _skip;

            public void Push(ReadOnlySpan<float> stereo)
            {
                lock (_gate)
                {
                    if (_side is null) return;
                    var skipped = Math.Min(_skip, stereo.Length / 2);
                    _skip -= skipped;
                    _side.Push(stereo[(skipped * 2)..]);
                }
            }

            public void Begin()
            {
                lock (_gate) (_side, _skip) = (new SongListener(), SongListener.Rate * 45 / 100); // Equalizer APO reloads and the player jumps.
            }

            public SongListener Take()
            {
                lock (_gate)
                {
                    var side = _side!;
                    _side = null;
                    return side;
                }
            }
        }

        private readonly Meter _before = new(), _after = new();
        private readonly MusicCapture _music;
        private readonly WasapiLoopbackCapture _output;
        private (EqPreset Bands, ParametricEq? Filters, double Preamp)? _playing;

        public Meters(string player)
        {
            _output = new WasapiLoopbackCapture();
            if (_output.WaveFormat is not { SampleRate: SongListener.Rate, Channels: 2, BitsPerSample: 32 })
                throw new NotSupportedException($"The log needs a 48 kHz stereo output, not {_output.WaveFormat}.");
            _output.DataAvailable += (_, e) => _after.Push(MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded)));
            _output.StartRecording();
            _music = new MusicCapture(player, _before.Push, () => { });
        }

        public void Begin(EqPreset bands, ParametricEq? filters, double preamp)
        {
            _playing = (bands, filters, preamp);
            _before.Begin();
            _after.Begin();
        }

        /// <summary>
        /// Compare the output with the input filtered at each FFT bin. The two captures are not sample-synchronized.
        /// </summary>
        public object? Finish()
        {
            if (_playing is not { } side) return null;
            _playing = null;
            var (input, output) = (_before.Take(), _after.Take());
            var before = input.ComparisonBands();
            var after = output.ComparisonBands();
            var usable = input.Seconds >= 3 && output.Seconds >= 3;
            var predicted = usable ? input.ComparisonBands(side.Bands, side.Filters) : null;
            var lufsBefore = input.Loudness();
            var lufsAfter = output.Loudness();
            return new
            {
                row = "heard", seconds = output.Seconds, inputSeconds = input.Seconds, usable, lufsBefore, lufsAfter,
                estimatedFromWhatPlayed = before is null ? (double?)null : side.Bands.LoudnessWith(side.Filters, before) + side.Preamp,
                measuredChange = lufsAfter - lufsBefore, bandsBefore = before, bandsAfter = after,
                added = predicted is null || after is null ? null : after.Select((db, i) => db - predicted[i] - side.Preamp).ToArray(),
            };
        }

        public void Dispose()
        {
            _music.Dispose();
            _output.Dispose();
        }
    }
#endif
}
