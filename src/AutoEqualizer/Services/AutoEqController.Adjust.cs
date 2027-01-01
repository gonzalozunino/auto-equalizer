using AutoEqualizer.Controls;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Personalization;

namespace AutoEqualizer.Services;

/// <summary>Moving the curve by hand, from the window, Lounge or the overlay. All three change the same adjustment.</summary>
public sealed partial class AutoEqController : ILiveEq
{
    /// <summary>
    /// The least time between two writes while the user drags. Waiting for the drag to stop would mean not hearing it, and
    /// Equalizer APO reads the whole file again after each write.
    /// </summary>
    internal static readonly TimeSpan LiveInterval = TimeSpan.FromMilliseconds(50);

    private bool _adjustingLive, _applyLive;
    private long _lastApply = -1000;

    private bool CanAdjust => _state.CanAdjust && !_disposed && !_comparing && !_profiles.IsCalibrating;

    double ILiveEq.ChangeAt(int band) => _state.Adjustment?.Changes[band] ?? 0;

    /// <summary>Changes one band by this many dB on top of whatever preset plays. It's heard while it moves.</summary>
    public bool AdjustBand(int band, double change)
    {
        if (!CanAdjust) return false;
        var next = EqAdjustment.With(_state.Adjustment, band, change);
        if (Equals(next, _state.Adjustment)) return true;
        // Moving the curve without hearing it would make no sense.
        if (_state.Bypassed && !SetBypass(false)) return false;
        ClearUndo(); // Only Save and Reset while there's a change.
        _adjustingLive = true;
        try { _state.Adjustment = next; }
        finally { _adjustingLive = false; }
        return true;
    }

    /// <summary>Puts one band back where the preset's original sound has it.</summary>
    public void ResetBand(int band) => AdjustBand(band, _state.DefaultGains[band] - _state.Gains[band]);

    /// <summary>
    /// Back to the preset's original sound: drops the adjustment and the saved edit of the genre that plays. A preset the user
    /// made has no other original than itself, as saved. Like Save, it can't be undone.
    /// </summary>
    public void ResetAdjustment()
    {
        if (!CanAdjust || !_state.HasAdjustment) return;
        Finish(_state.DefaultGains, learnedFrom: null);
    }

    /// <summary>Writes the adjustment in the preset that plays. Auto stays as it is.</summary>
    public void SaveAdjustment()
    {
        if (!CanAdjust || _state.AdjustmentInUse is not { } adjustment) return;
        // What only this output learned must not end up in the preset, as in the editor.
        var draft = DraftCurrent();
        var edited = adjustment.Apply(draft.Start);
        Finish(draft.ToSave(edited), draft.SourceToSave(edited));
    }

    // The file first, and then both changes together, so what plays never has the adjustment twice or not at all.
    private void Finish(IReadOnlyList<double> gains, Genre? learnedFrom)
    {
        if (_state.ActiveCustom is { } custom)
        {
            if (!gains.SequenceEqual(custom.Gains))
            {
                var index = _state.Customs.IndexOf(custom);
                var updated = custom with { Gains = [.. gains], LearnedFrom = custom.LearnedFrom ?? learnedFrom?.ToString() };
                if (index < 0 || !PersistCustoms(_state.Customs.Select((p, i) => i == index ? updated : p))) return;
                _state.Customs[index] = updated;
                _state.ActiveCustom = updated;
            }
            _state.Adjustment = null;
        }
        else
        {
            var changes = !gains.SequenceEqual(_state.GenrePresets.GainsFor(_state.Genre));
            if (changes && !TrySave(() => _state.GenrePresets.Set(_state.Genre, gains))) return;
            _state.Adjustment = null;
            if (changes) _state.OnGenrePresetsChanged();
        }
        if (_state.Status is SaveFailed or ChangeNotSaved) _state.Status = ""; // It worked this time.
    }

    /// <summary>
    /// Writes soon, and keeps writing while changes keep coming. Every other change waits until it's the last one instead.
    /// </summary>
    private void ScheduleLiveApply()
    {
        _applyLive = true;
        // Already on its way. Also a retry, which is later: a file in use isn't freed by asking more often.
        if (_applyTimer.IsEnabled && (_applyTimer.Interval <= LiveInterval || _applyFailures > 0)) return;
        _applyTimer.Stop();
        var wait = LiveInterval.TotalMilliseconds - (Environment.TickCount64 - _lastApply);
        _applyTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(wait, 1, LiveInterval.TotalMilliseconds));
        _applyTimer.Start();
    }
}
