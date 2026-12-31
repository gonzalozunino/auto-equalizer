using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using AutoEqualizer.Services;
using AutoEqualizer.Themes;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AutoEqualizer.Controls;

/// <summary>Uses only the player's Windows peak meter. No samples or endpoint-wide levels.</summary>
public sealed class MusicGlow : FrameworkElement
{
    private AppState? _state;
    private CancellationTokenSource? _stop;
    private readonly RadialGradientBrush _light = new() { RadiusX = .82, RadiusY = .84 };

    public MusicGlow()
    {
        IsHitTestVisible = false;
        Opacity = 0;
        Loaded += (_, _) => { ThemeManager.Changed += Refresh; Connect(DataContext as AppState); };
        Unloaded += (_, _) => { ThemeManager.Changed -= Refresh; Connect(null); };
        DataContextChanged += (_, _) => { if (IsLoaded) Connect(DataContext as AppState); };
        IsVisibleChanged += (_, _) => Refresh();
    }

    private void Connect(AppState? state)
    {
        if (_state != null) _state.PropertyChanged -= Changed;
        _state = state;
        if (_state != null) _state.PropertyChanged += Changed;
        Refresh();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.IsPlaying) or nameof(AppState.Output)
            or nameof(AppState.MeterPlayer) or nameof(AppState.InCall) or nameof(AppState.ListenToSongs))
            Refresh();
    }

    private void Refresh(object? sender = null, EventArgs? args = null)
    {
        _stop?.Cancel();
        _stop = null;
        Opacity = 0;
        if (!IsVisible || SystemParameters.HighContrast || !ThemeManager.CurrentMotion.AllowsLiveVisualizer ||
            _state is not { IsPlaying: true, InCall: false, Output.EndpointId: Guid id, MeterPlayer.Length: > 0 } ||
            TryFindResource("AeAccentBrush") is not SolidColorBrush accent) return;

        _light.GradientStops.Clear();
        _light.GradientStops.Add(new GradientStop(accent.Color, 0));
        _light.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.Color.R, accent.Color.G, accent.Color.B), 1));
        _stop = new();
        _ = Animate(_state.MeterPlayer, id, _state.ListenToSongs, _stop);
    }

    private async Task Animate(string player, Guid id, bool listen, CancellationTokenSource stop)
    {
        var token = stop.Token;
        var clock = Stopwatch.StartNew();
        var envelope = new Envelope();
        var peak = 0f;
        var reader = listen ? Task.Run(() => Read(player, id, value => Volatile.Write(ref peak, value), token)) : Task.CompletedTask;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var t = clock.Elapsed.TotalSeconds;
                var pulse = envelope.Step(Volatile.Read(ref peak));
                _light.Center = _light.GradientOrigin = new Point(.43 + .26 * Math.Sin(t * .39), .21 + .12 * Math.Cos(t * .6));
                Opacity = .025 + .008 * Math.Sin(t * 1.4) + .055 * pulse;
                await Task.Delay(33, token);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            await reader;
            stop.Dispose();
        }
    }

    internal sealed class Envelope
    {
        private double _average, _level;
        public double Step(float peak)
        {
            peak = float.IsFinite(peak) ? Math.Clamp(peak, 0, 1) : 0;
            _average += (peak - _average) * .055;
            var hit = Math.Clamp((peak - .8 * _average) / Math.Max(.05, _average) * 1.35, 0, 1);
            _level += (hit - _level) * (hit > _level ? .62 : .15);
            return _level;
        }
    }

    private static async Task Read(string player, Guid id, Action<float> publish, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var devices = new MMDeviceEnumerator();
                using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (!output.ID.EndsWith(id.ToString("B"), StringComparison.OrdinalIgnoreCase)) return;
                var ids = new HashSet<uint>();
                foreach (var p in Process.GetProcessesByName(MusicCapture.ProcessName(player)))
                    using (p) ids.Add((uint)p.Id);
                var sessions = output.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count && !token.IsCancellationRequested; i++)
                {
                    using var session = sessions[i];
                    if (!ids.Contains(session.GetProcessID)) continue;
                    var meter = session.AudioMeterInformation;
                    while (!token.IsCancellationRequested && session.State == AudioSessionState.AudioSessionStateActive)
                    {
                        publish(meter.MasterPeakValue);
                        await Task.Delay(33, token);
                    }
                    publish(0);
                }
                await Task.Delay(1500, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine(ex); }
        finally { publish(0); }
    }

    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(_light, null, new Rect(RenderSize));
}
