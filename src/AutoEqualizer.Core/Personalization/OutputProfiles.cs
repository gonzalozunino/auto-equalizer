using AutoEqualizer.Core.Listening;
using AutoEqualizer.Core.Parametric;
using AutoEqualizer.Core.Personalization.Learning;
using System.Text.Json;

namespace AutoEqualizer.Core.Personalization;

/// <summary>One local file per Windows endpoint. A broken file cannot affect another output.</summary>
public sealed class OutputProfiles
{
    private readonly string folder;
    private readonly LearnedPreferences _learned;
    private int _editVersion;
    public LearningModel Learning { get; }
    internal int SavedChanges => _learned.SavedChanges;

    public OutputProfiles(string directory, string? learningFolder = null)
    {
        folder = directory;
        _learned = new LearnedPreferences(learningFolder ?? Path.Combine(folder, "learned-preferences"), folder);
        Learning = new LearningModel(_learned);
        Learning.SoundChanged += (_, _) => _editVersion++;
    }

    // Profiles saved before the bypass switch was added are enabled by default.
    // Headphones: the correction that was playing when it was calibrated, or null, and how much of it.
    private sealed record Entry(SoundProfile Profile, double Intensity, bool Enabled = true, string? Headphones = null, double? HeadphonesAmount = null);
    private static readonly JsonSerializerOptions Json = new() { RespectRequiredConstructorParameters = true };
    private Entry? _active;
    private Guid? _endpoint;
    private Calibration? _session;

    public double? Intensity => _active?.Intensity;
    public bool Enabled => _active?.Enabled == true && Fits;

    /// <summary>
    /// The id of the headphone correction that plays under everything on this output, or null. A profile calibrated with
    /// another one, or with none, already makes up for part of it, so it waits: together they would correct twice.
    /// </summary>
    public string? Headphones { get; private set; }

    private bool Fits => _active?.Headphones == Headphones;

    /// <summary>The profile is on, but it was calibrated with another headphone correction than the one in use.</summary>
    public bool WaitsForCalibration => _active?.Enabled == true && !Fits;

    /// <summary>How much of the correction plays, from 0 to 1.</summary>
    public double HeadphonesAmount { get; private set; } = 1;

    /// <summary>How much of it played when the profile was calibrated. Null without a profile that fits, or if it isn't known.</summary>
    public double? CalibratedAmount => Fits && Headphones is not null ? _active?.HeadphonesAmount : null;

    public void SetHeadphones(string? id, double amount = 1)
    {
        HeadphonesAmount = amount;
        if (id == Headphones) return;
        Headphones = id;
        _editVersion++;
        if (!Enabled) Learning.Hide();
    }

    public bool IsCalibrating => _session != null;
    public bool LoadFailed { get; private set; }
    public bool CanCalibrate => !LoadFailed && _endpoint != null && !IsCalibrating;

    private string FileFor(Guid id) => Path.Combine(folder, id.ToString("N") + ".json");

    /// <summary>Returns false for unreadable data. Never carry a correction over to an unverified output.</summary>
    public bool Select(OutputDevice output)
    {
        var id = output.Status == OutputStatus.Registered && output.EndpointId != Guid.Empty
            ? output.EndpointId : null;
        if (_endpoint == id && !LoadFailed)
        {
            if (!Learning.Readable || Learning.OutputName != output.Name) Learning.Select(id, output.Name);
            return true;
        }
        _endpoint = id;
        LoadFailed = false;
        _active = null;
        var previous = _session;
        _session = null;
        try
        {
            return id is null || Load(id.Value);
        }
        finally
        {
            Learning.Select(id, output.Name);
            previous?.Invalidate();
        }
    }

    /// <summary>Revoke the current dialog before another playback mode takes ownership.</summary>
    public void CancelCalibration()
    {
        var previous = _session;
        _session = null;
        previous?.Invalidate();
    }

    private bool Load(Guid id)
    {
        LoadFailed = false;
        try
        {
            var entry = JsonSerializer.Deserialize<Entry>(File.ReadAllText(FileFor(id)), Json);
            if (entry?.Profile is null || !(entry.Intensity >= 0 && entry.Intensity <= 1)) throw new JsonException("Invalid profile.");
            _active = entry;
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                   or ArgumentException or InvalidOperationException)
        {
            LoadFailed = true;
            return false;
        }
    }

    /// <summary>
    /// Lets the user calibrate again when the profile can't be read. The file is renamed, never deleted, and if it turns
    /// out to be readable by now it's used instead. False if nothing changed.
    /// </summary>
    public bool StartOver(Guid confirmedOutput)
    {
        if (!LoadFailed || _endpoint != confirmedOutput) return false;
        if (!Learning.Readable) Learning.Select(confirmedOutput, Learning.OutputName);
        if (Load(confirmedOutput)) return true;
        try
        {
            // An older profile also held what was learned. If that part can't be read either, it stays in the copy.
            if (Learning.Readable && !_learned.PreserveLegacy(confirmedOutput)) return false;
            var path = FileFor(confirmedOutput);
            File.Move(path, $"{path}.unreadable-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        LoadFailed = false;
        if (!Learning.Readable) Learning.Select(confirmedOutput, Learning.OutputName);
        return true;
    }

    /// <param name="learned">
    /// Adds what this output learned for the preset's genre, only to the bands that are still as shipped. An edited band
    /// already has the user's change in it.
    /// </param>
    public EqPreset Compose(EqPreset basis, double boost, bool learned = false)
    {
        var entry = Enabled ? _active : null;
        var gains = learned ? WithLearned(basis.Genre, basis.Gains)
            : entry?.Profile.Apply(basis.Gains, entry.Intensity) ?? basis.Gains;
        return EqPreset.Create(basis.Genre, LowVolumeBoost.Apply(gains, boost));
    }

    /// <summary>
    /// Everything that shapes the sound on this output, in the order it's applied, starting with the preset. Layers that
    /// aren't in use are left out. The last one's <see cref="SoundLayer.After"/> is what plays.
    /// </summary>
    /// <param name="songChange">What changes in each band for the playing song, or null.</param>
    /// <param name="fix">What Sound Assistant changes in the playing song, or null.</param>
    public IReadOnlyList<SoundLayer> Stack(EqPreset preset, double boost, bool learned, SoundSession? session,
        IReadOnlyList<double>? songChange = null, SongFix? fix = null)
    {
        var layers = new List<SoundLayer> { new(SoundLayerKind.Preset, DefaultPresets.For(Genre.Flat).Gains, preset.Gains) };
        void Add(SoundLayerKind kind, IReadOnlyList<double> after) => layers.Add(new(kind, layers[^1].After, after));
        if (Enabled && Intensity > 0) Add(SoundLayerKind.MySound, Compose(preset, 0, learned).Gains);
        if (boost > 0) Add(SoundLayerKind.LowVolume, Compose(preset, boost, learned).Gains);
        // On top, so the bands it eases keep what was learned here for the preset.
        if (songChange != null) Add(SoundLayerKind.Song, layers[^1].After.Select((g, i) => Math.Max(g + songChange[i], EqPreset.MinGain)).ToArray());
        // After the changes learned here, which only fit the bands that a preset leaves alone.
        if (session != null) Add(SoundLayerKind.Session, session.Apply(layers[^1].After));
        // Filters between the bands, so here they are only what they do at each band.
        if (fix != null) Add(SoundLayerKind.SongFix, fix.AtBands(layers[^1].After));
        return layers;
    }

    /// <summary>Freeze the actual output before the session, even when replacing an existing session.</summary>
    public double[] SessionBasis(EqPreset preset, double boost, bool learned, IReadOnlyList<double>? songChange = null) =>
        Stack(preset, boost, learned, null, songChange)[^1].After.ToArray();

    private IReadOnlyList<double> WithLearned(Genre genre, IReadOnlyList<double> gains)
    {
        if (!Enabled || _active is not { } entry) return gains;
        var calibrated = entry.Profile.Apply(gains, entry.Intensity);
        if (entry.Intensity == 0 || !Learning.Enabled) return calibrated;
        var shipped = DefaultPresets.For(genre).Gains;
        var learned = _learned.Apply(entry.Profile, genre).Apply(gains, entry.Intensity);
        return calibrated.Select((g, i) => PresetDraft.Same(gains[i], shipped[i]) ? learned[i] : g).ToArray();
    }

    /// <summary>
    /// Opens a preset for editing with the sound it has on this output. Presets are shared by every output, so
    /// <see cref="PresetDraft.ToSave"/> leaves out what was only learned here.
    /// </summary>
    /// <param name="genre">The genre the preset comes from, or null if it has none.</param>
    public PresetDraft Draft(Genre? genre, IReadOnlyList<double> gains)
    {
        if (genre is not Genre source) return new PresetDraft(null, gains, gains, gains);
        var shipped = DefaultPresets.For(source).Gains;
        return new PresetDraft(source, gains, Audible(source, gains), Audible(source, shipped));
    }

    // Only the learned change: playback adds the calibration to a draft.
    private double[] Audible(Genre genre, IReadOnlyList<double> gains)
    {
        if (!Enabled || _active is not { } entry) return gains.ToArray();
        var calibrated = entry.Profile.Apply(gains, entry.Intensity);
        var learned = WithLearned(genre, gains);
        return gains.Select((g, i) => learned[i] == calibrated[i] ? g
            : Math.Clamp(Math.Round(g + learned[i] - calibrated[i], 1), EqPreset.MinGain, EqPreset.MaxGain)).ToArray();
    }

    // Only a successful save from the same editing context can teach the model.
    public Func<IReadOnlyList<double>, bool>? BeginEdit(Genre? source, IReadOnlyList<double> gains)
    {
        if (source is null || _endpoint is not Guid output || !Learning.Enabled ||
            !Enabled || _active is not { Intensity: > 0 } entry || IsCalibrating)
            return null;
        var before = gains.ToArray();
        var version = _editVersion;
        bool used = false;
        return after =>
        {
            if (used) return true;
            used = true;
            if (version != _editVersion || _endpoint != output || !Enabled || _active is not { Intensity: > 0 } active ||
                !ReferenceEquals(entry.Profile, active.Profile) || IsCalibrating) return true;
            return Learning.PresetSaved(output, source, before, after);
        };
    }

    public bool SetPlayback(bool enabled, double intensity)
    {
        if (_active is null || IsCalibrating || !(intensity >= 0 && intensity <= 1)) return false;
        // Turning it on by hand is the user's word that it fits. Until then, a profile that waits stays as it was.
        var entry = Fits || !enabled && !_active.Enabled ? _active with { Enabled = enabled, Intensity = intensity }
            : enabled ? _active with { Enabled = true, Intensity = intensity, Headphones = Headphones, HeadphonesAmount = HeadphonesAmount }
            : _active with { Intensity = intensity };
        return entry == _active || Store(entry);
    }

    public bool Remove(Guid confirmedOutput)
    {
        if (_active is null || IsCalibrating || _endpoint != confirmedOutput) return false;
        try
        {
            if (!_learned.PreserveLegacy(confirmedOutput)) return false;
            File.Delete(FileFor(confirmedOutput));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        _active = null;
        Learning.Hide();
        return true;
    }

    private bool Store(Entry entry)
    {
        if (LoadFailed || _endpoint is not Guid id) return false;
        try
        {
            if (!_learned.PreserveLegacy(id)) return false;
            Directory.CreateDirectory(folder);
            if (SafeFileWriter.Write(FileFor(id), JsonSerializer.Serialize(entry)) != null) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        _active = entry;
        if (!entry.Enabled || entry.Intensity == 0 || IsCalibrating) Learning.Hide();
        return true;
    }

    private static EqPreset Compose(EqPreset basis, double boost, Entry? entry)
    {
        var gains = entry?.Profile.Apply(basis.Gains, entry.Intensity) ?? basis.Gains;
        return EqPreset.Create(basis.Genre, LowVolumeBoost.Apply(gains, boost));
    }

    /// <param name="filters">What plays on top of everything meanwhile. Both sides of a comparison are matched with it.</param>
    public Calibration Begin(EqPreset basis, double boost, Func<EqPreset, double, bool> preview, ParametricEq? filters = null)
    {
        if (!CanCalibrate) throw new InvalidOperationException("Select a registered output first.");
        return _session = new Calibration(this, EqPreset.Create(basis.Genre, basis.Gains.ToArray()), boost, preview, filters);
    }

    /// <summary>Only callbacks from the current modal window can play or save. Dispose on every close path.</summary>
    public sealed class Calibration : IDisposable
    {
        private readonly OutputProfiles _owner;
        private readonly EqPreset _basis;
        private readonly double _boost;
        private readonly ParametricEq? _filters;
        private Func<EqPreset, double, bool> _preview;
        private bool _local;
        private bool _saved;
        internal Calibration(OutputProfiles owner, EqPreset basis, double boost, Func<EqPreset, double, bool> preview, ParametricEq? filters)
        {
            (_owner, _basis, _boost, _preview, _filters) = (owner, basis, boost, preview, filters);
        }

        public event Action? OutputChanged;
        internal void Invalidate() => OutputChanged?.Invoke();
        private bool Current => !_saved && _owner._session == this;

        // Hold system EQ flat for the whole reference session. Only the in-memory
        // renderer receives the changing curves, including the final comparison.
        public bool UseReference(Func<EqPreset, double, bool> render)
        {
            ArgumentNullException.ThrowIfNull(render);
            if (!Current || _local || !_preview(DefaultPresets.For(Genre.Flat), 0) || !Current) return false;
            _preview = render;
            _local = true;
            return true;
        }

        // The engine already loudness-matched these pairs. No existing EQ or boost on top.
        public bool Audition(EqPreset preset) => Current && _preview(preset, _local ? preset.ComparisonChangeBefore(_filters) : 0);

        public bool Compare(SoundProfile profile, double intensity, bool after)
        {
            if (!Current) return false;
            var original = Compose(_basis, _boost, null);
            var corrected = Compose(_basis, _boost, new Entry(profile, intensity));
            var selected = after ? corrected : original;
            var other = after ? original : corrected;
            // Attenuate only the louder side. Never spend the headroom reserved for peaks.
            return _preview(selected, _local ? selected.MatchCutBefore(other, _filters) : selected.MatchCut(other, _filters));
        }

        public bool Save(SoundProfile profile, double intensity)
        {
            if (!Current || profile is null || !(intensity >= 0 && intensity <= 1))
                return false;
            if (!_owner.Store(new Entry(profile, intensity, Headphones: _owner.Headphones, HeadphonesAmount: _owner.HeadphonesAmount))) return false;
            _saved = true;
            return true;
        }

        public void Dispose()
        {
            if (_owner._session == this) _owner._session = null;
        }
    }
}
