using AutoEqualizer.Core;
using AutoEqualizer.Core.Headphones;
using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;

namespace AutoEqualizer.Services;

/// <summary>Corrects the headphones themselves, on their own output and under everything else.</summary>
public sealed partial class AutoEqController
{
    private readonly HeadphoneOutputs _headphones;

    /// <summary>What plays on top of the bands: the headphones' correction and what was changed for the song. Null if there's nothing.</summary>
    private ParametricEq? WithHeadphones(SongFix? fix) => WithHeadphones(_headphones.Current?.Filters, fix);

    private ParametricEq? WithHeadphones(ParametricEq? headphones, SongFix? fix)
    {
        if (fix is null) return headphones;
        if (_chain.All is null || _chain.Headphones != headphones || _chain.Fix != fix)
            _chain = (headphones, fix, new([.. headphones?.Filters ?? [], .. fix.Filters.Filters]));
        return _chain.All;
    }

    /// <summary>The last chain made. One chain remembers its own curve, and it's asked for many times.</summary>
    private (ParametricEq? Headphones, SongFix? Fix, ParametricEq? All) _chain;

    private void SelectHeadphones(OutputDevice output)
    {
        if (!_headphones.Select(output)) _state.Status = "Couldn't load the correction for these headphones. Choose them again in Settings.";
        _profiles.SetHeadphones(IdOf(_headphones.Current), _headphones.Current?.Amount ?? 1);
    }

    /// <summary>My Sound depends on it, and the windows show both.</summary>
    private void SyncHeadphones()
    {
        _profiles.SetHeadphones(IdOf(_headphones.Current), _headphones.Current?.Amount ?? 1);
        _state.Headphones = _headphones.Current;
        _state.HeadphoneOffer = _headphones is { HasOutput: true, Current: null, Declined: false }
            ? HeadphoneCatalog.Default.Match(_state.Output.Name) : null;
        _state.ProfileEnabled = _profiles.Enabled;
        _state.ProfileWaits = _profiles.WaitsForCalibration;
        _state.ProfileCalibratedAt = OutdatedAmount;
    }

    /// <summary>
    /// The amount My Sound was calibrated with, if the one in use sounds clearly different: 2 dB or more somewhere. My Sound
    /// still plays, because it was made for these headphones, but calibrating again would suit it better.
    /// </summary>
    private double? OutdatedAmount =>
        _profiles is { Enabled: true, CalibratedAmount: { } then } && _headphones.Current is { Filters: not null } now &&
        Math.Abs(then - now.Amount) * now.Correction.LargestDb >= 2 ? then : null;

    private static string? IdOf(HeadphoneSetting? setting) => setting?.Filters is null ? null : setting.Correction.Id;

    /// <summary>A correction can be chosen for the output in use.</summary>
    public bool CanCorrectHeadphones => CanCalibrate && _headphones.HasOutput;

    /// <summary>The user doesn't want the correction that was offered. It can still be chosen in Settings.</summary>
    public void DeclineHeadphones()
    {
        if (_headphones.Decline()) _state.Status = "You can still correct these headphones in Settings, under My Sound.";
        _state.HeadphoneOffer = null; // Even if it couldn't be saved: not again now.
    }

    /// <summary>Corrects this output from now on, or no longer with null. False if it couldn't be saved.</summary>
    public bool SetHeadphones(HeadphoneSetting? setting)
    {
        if (!_watchingOutput || !_headphones.Set(setting))
        {
            _state.Status = "Couldn't save the headphone correction. Check the selected output and try again.";
            return false;
        }
        SyncHeadphones();
        _state.Status = setting switch
        {
            null => "Removed the headphone correction for this output.",
            { Filters: null } => "Headphone correction off.",
            _ => $"Correcting {setting.Correction.Name}.",
        };
        ApplyToApo(instant: true);
        return true;
    }

    /// <summary>
    /// Plays what is on now with the correction or without any, both as loud as the quieter one. My Sound is in it only if it
    /// was calibrated for that. False if it couldn't.
    /// </summary>
    public bool CompareHeadphones(HeadphoneSetting candidate, bool after)
    {
        if (!CanCorrectHeadphones) return false;
        BeginComparing();
        var (play, other) = (Side(after ? candidate : null), Side(after ? null : candidate));
        // Neither side goes over what it plays with outside this window.
        double Loudness((EqPreset Bands, ParametricEq? Filters, double Preamp) side) => side.Bands.LoudnessWith(side.Filters) + side.Preamp;
        var cut = play.Bands.PreampWith(play.Filters) - play.Preamp + Math.Max(0, Loudness(play) - Loudness(other));
        return _apo.Apply(play.Bands, "Headphone correction", cut, play.Filters);
    }

    /// <summary>How many dB quieter the music plays with the correction, because its boosts need room.</summary>
    public double HeadphoneLoudnessLoss(HeadphoneSetting candidate)
    {
        var flat = DefaultPresets.For(Genre.Flat);
        return flat.Preamp + flat.LoudnessChange - flat.PreampWith(candidate.Filters) - flat.LoudnessWith(candidate.Filters);
    }

    private (EqPreset Bands, ParametricEq? Filters, double Preamp) Side(HeadphoneSetting? headphones)
    {
        var (inUse, amount) = (_profiles.Headphones, _profiles.HeadphonesAmount);
        _profiles.SetHeadphones(IdOf(headphones));
        try
        {
            var bands = EqPreset.Create(_state.Genre, [.. ActiveLayers()[^1].After]);
            var filters = WithHeadphones(headphones?.Filters, FixInUse);
            return (bands, filters, Math.Min(bands.PreampWith(filters), PreampCeiling(bands, headphones?.Filters, _state.SessionInUse)));
        }
        finally { _profiles.SetHeadphones(inUse, amount); }
    }
}
