internal enum Split
{
    Train, Validation, Test,

    /// <summary>Written for the multi-track experiment, after the results of <see cref="Test"/> were known.</summary>
    NewTest,

    /// <summary>Generated families for the search for a better rule. See <see cref="FamilyGenerator"/>.</summary>
    Search,

    /// <summary>
    /// The final check of that search: ten families written by hand, and generated ones. Both were committed before the
    /// first attempt and are only run once an attempt has been chosen.
    /// </summary>
    SealedWritten, SealedGenerated,
}

/// <summary>What the generator set out to make. Decided here, never read from the measured shares.</summary>
internal enum Intent
{
    /// <summary>Lows, mids and highs at ordinary levels. The only kind that gets a tonal fault added.</summary>
    Balanced,

    /// <summary>Bass-heavy or bright on purpose. Nothing is wrong with it, so any activation is false.</summary>
    LowLed, BrightLed,

    /// <summary>A few bare tones. There is no mix to judge.</summary>
    Sparse,
}

/// <summary>
/// A way of building sound. <paramref name="LowDb"/> and <paramref name="HighDb"/> are the usual levels of the lows and
/// the highs next to the mids; each source moves both by up to 3 dB.
/// </summary>
internal sealed record Family(
    string Name, Split Split, Intent Intent, double LowDb, double HighDb, Action<Layer, Layer, Layer, Rng> Build);

internal sealed record Source(Family Family, int Seed)
{
    private Rng Random() => new((ulong)Seed * 1_000_003 + 17);

    /// <summary>
    /// The shelf corners of the faults added to this source. They belong to the source, not to a variant.
    /// </summary>
    public (double Bass, double High) FaultCorners()
    {
        var random = new Rng((ulong)Seed * 7_919 + 5);
        return (random.Range(100, 220), random.Range(2500, 6000));
    }

    /// <summary>Interleaved stereo. Notes and levels are the same at every sample rate; only the noise differs.</summary>
    public float[] Render(int rate, int seconds)
    {
        var random = Random();
        Rng build = random.Fork(), mix = random.Fork(), noise = random.Fork();
        Layer low = new(rate, seconds, noise.Fork()), mid = new(rate, seconds, noise.Fork()), high = new(rate, seconds, noise.Fork());
        Family.Build(low, mid, high, build);

        double lowGain = Gain(low, Family.LowDb + mix.Range(-3, 3)), midGain = Gain(mid, 0), highGain = Gain(high, Family.HighDb + mix.Range(-3, 3));
        var samples = new float[rate * seconds * 2];
        double sum = 0, peak = 1e-9;
        for (var i = 0; i < samples.Length; i++)
        {
            var at = i / 2;
            var value = i % 2 == 0
                ? low.Left[at] * lowGain + mid.Left[at] * midGain + high.Left[at] * highGain
                : low.Right[at] * lowGain + mid.Right[at] * midGain + high.Right[at] * highGain;
            samples[i] = (float)value;
            sum += value * value;
            peak = Math.Max(peak, Math.Abs(value));
        }
        var level = Math.Pow(10, mix.Range(-26, -16) / 20) / Math.Sqrt(sum / samples.Length);
        level = Math.Min(level, 0.9 / peak);
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (float)(samples[i] * level);
        return samples;
    }

    private static double Gain(Layer layer, double db)
    {
        var rms = layer.Rms();
        return rms < 1e-9 ? 0 : Math.Pow(10, db / 20) / rms;
    }
}

/// <summary>
/// Every family belongs to one split, and the seeds of the splits don't overlap either. Variants are only made after
/// that, so no variant of a training source can reach the validation or test data.
/// </summary>
internal static partial class Sources
{
    public static readonly Family[] Families =
    [
        new("band", Split.Train, Intent.Balanced, 0, -13, Band),
        new("pulse groove", Split.Train, Intent.Balanced, 2, -11, PulseGroove),
        new("speech", Split.Train, Intent.Balanced, -8, -14, (l, m, h, r) => Speech(l, m, h, r, 100, 180, 0.12)),
        new("noise texture", Split.Train, Intent.Balanced, 0, -12, Texture),
        new("plucks", Split.Train, Intent.Balanced, -4, -15, Plucks),
        new("bass groove", Split.Train, Intent.LowLed, 8, -12, PulseGroove),
        new("bright percussion", Split.Train, Intent.BrightLed, -2, -3, BrightPercussion),

        new("arpeggio", Split.Validation, Intent.Balanced, -1, -11, Arpeggio),
        new("organ", Split.Validation, Intent.Balanced, 1, -18, Organ),
        new("narration", Split.Validation, Intent.Balanced, -6, -12, (l, m, h, r) => Speech(l, m, h, r, 85, 120, 0.3)),
        new("sub line", Split.Validation, Intent.LowLed, 8, -13, SubLine),
        new("shaker and strings", Split.Validation, Intent.BrightLed, -4, -2, ShakerAndStrings),
        new("two tones", Split.Validation, Intent.Sparse, 0, -20, (l, m, h, r) => BareTones(l, m, r, 2)),

        new("waltz", Split.Test, Intent.Balanced, 1, -14, Waltz),
        new("FM keys", Split.Test, Intent.Balanced, -2, -12, FmKeys),
        new("drone and shaker", Split.Test, Intent.Balanced, 3, -10, DroneAndShaker),
        new("dialogue", Split.Test, Intent.Balanced, -8, -13, Dialogue),
        new("hits", Split.Test, Intent.Balanced, 0, -9, Hits),
        new("bass solo", Split.Test, Intent.LowLed, 9, -14, BassSolo),
        new("cymbals", Split.Test, Intent.BrightLed, -3, -2, Cymbals),
        new("bells", Split.Test, Intent.Sparse, 0, -20, (l, m, h, r) => BareTones(l, m, r, 3)),

        new("brass", Split.NewTest, Intent.Balanced, 0, -15, Brass),
        new("marimba", Split.NewTest, Intent.Balanced, -3, -16, Marimba),
        new("strummed guitar", Split.NewTest, Intent.Balanced, -3, -10, Strum),
        new("voice over a beat", Split.NewTest, Intent.Balanced, 3, -11, VoiceOverBeat),
        new("snare and synth", Split.NewTest, Intent.Balanced, 2, -9, SnareAndSynth),
        new("bowed strings", Split.NewTest, Intent.Balanced, -5, -17, BowedStrings),
        new("long kicks", Split.NewTest, Intent.LowLed, 9, -11, LongKicks),
        new("offbeat bass", Split.NewTest, Intent.LowLed, 7, -15, OffbeatBass),
        new("open hats", Split.NewTest, Intent.BrightLed, -1, -3, OpenHats),
        new("tambourine", Split.NewTest, Intent.BrightLed, -5, -4, Tambourine),

        // Levels drawn at random from the ranges of the families above, not chosen.
        new("choir", Split.SealedWritten, Intent.Balanced, -1, -13, Choir),
        new("banjo roll", Split.SealedWritten, Intent.Balanced, -7, -11, BanjoRoll),
        new("piano ballad", Split.SealedWritten, Intent.Balanced, -7, -17, PianoBallad),
        new("brushes and upright bass", Split.SealedWritten, Intent.Balanced, 3, -12, Brushes),
        new("chip melody", Split.SealedWritten, Intent.Balanced, -2, -12, ChipMelody),
        new("radio host over music", Split.SealedWritten, Intent.Balanced, -4, -12, RadioHost),
        new("rolling sub", Split.SealedWritten, Intent.LowLed, 8, -15, RollingSub),
        new("slap bass", Split.SealedWritten, Intent.LowLed, 8, -11, SlapBass),
        new("glockenspiel and hats", Split.SealedWritten, Intent.BrightLed, -2, -3, Glockenspiel),
        new("crash-heavy drums", Split.SealedWritten, Intent.BrightLed, -2, -3, CrashHeavy),

        .. FamilyGenerator.Create(Split.Search, 40),
        .. FamilyGenerator.Create(Split.SealedGenerated, 40),
    ];

    private static int FirstSeed(Split split) => split switch { Split.Train => 1_000, Split.Validation => 200_000, Split.Test => 300_000, Split.NewTest => 400_000,
        Split.Search => 500_000, Split.SealedWritten => 600_000, _ => 700_000 };

    /// <param name="first">Skips that many seeds of every family, for sources that nothing else has used.</param>
    public static Source[] Of(Split split, int perFamily, int first = 0)
    {
        var families = Families.Where(f => f.Split == split).ToArray();
        return [.. families.SelectMany((family, f) =>
            Enumerable.Range(0, perFamily).Select(i => new Source(family, FirstSeed(split) + f * 1_000 + first + i)))];
    }

    private static double Hz(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);

    private static readonly int[] Scale = [0, 2, 3, 5, 7, 9, 10, 12];

    private static void Band(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(80, 140);
        var root = r.Int(28, 40);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Note(t, beat * 0.9, Hz(root + Scale[r.Int(0, 5)]), 1, 4, 1.5, 0.5);
            low.Tone(t, 0.2, 55, 1.2, 0.07);
            if (r.Chance(0.6))
                foreach (var step in (int[])[0, 4, 7])
                    mid.Note(t, beat * 1.5, Hz(root + 24 + step + Scale[r.Int(0, 4)]), 0.5, 8, 1, 0.6, r.Range(-0.6, 0.6));
            high.Noise(t, 0.1, 6000, 14000, 1, 0.04, 0.3);
            high.Noise(t + beat / 2, 0.08, 6000, 14000, 0.6, 0.03, 0.3);
        }
    }

    private static void PulseGroove(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(110, 150), kick = r.Range(45, 65), bass = r.Range(45, 90), pad = r.Range(180, 320);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Tone(t, 0.25, kick, 1.5, 0.1);
            low.Note(t + beat / 2, beat / 2, bass, 1, 3, 1.3);
            mid.Note(t + beat / 4, beat / 2, pad * (r.Chance(0.3) ? 1.5 : 1), 0.7, 10, 0.8, 0.2, r.Range(-0.5, 0.5));
            high.Noise(t + beat / 2, 0.12, 7000, 15000, 1, 0.05);
        }
    }

    // Lows are the fundamental, mids the harmonics through three formants, highs the hiss of the consonants.
    private static void Speech(Layer low, Layer mid, Layer high, Rng r, double minHz, double maxHz, double pause)
    {
        var voice = r.Range(minHz, maxHz);
        for (double t = 0; t < low.Seconds;)
        {
            Syllable(low, mid, high, r, voice, ref t);
            if (r.Chance(pause))
                t += r.Range(0.2, 0.6);
        }
    }

    private static void Syllable(Layer low, Layer mid, Layer high, Rng r, double voice, ref double t)
    {
        double length = r.Range(0.12, 0.3), hz = voice * r.Range(0.9, 1.15);
        double[] formants = [r.Range(300, 800), r.Range(900, 2200), r.Range(2300, 2900)];
        if (r.Chance(0.5))
        {
            var hiss = r.Range(0.05, 0.12);
            high.Noise(t, hiss, 4000, 9000, r.Range(0.5, 1), 1e9, 0, 0.01);
            t += hiss;
        }
        low.Tone(t, length, hz, 1, 1e9, 0, 0.03);
        for (var h = 2; h * hz < 3400; h++)
        {
            double weight = 0;
            for (var f = 0; f < formants.Length; f++)
                weight += Math.Exp(-Math.Pow((h * hz - formants[f]) / 150, 2)) / (f + 1);
            mid.Tone(t, length, hz * h, 0.1 / h + weight, 1e9, 0, 0.03);
        }
        t += length;
    }

    private static void Texture(Layer low, Layer mid, Layer high, Rng r)
    {
        for (double t = 0; t < low.Seconds; t += 1.5)
        {
            low.Noise(t, 2, 40, r.Range(90, 130), r.Range(0.8, 1.2), 1e9, 0, 0.4);
            mid.Noise(t, 2, r.Range(250, 500), r.Range(1200, 2500), r.Range(0.8, 1.2), 1e9, 0, 0.4);
            high.Noise(t, 2, 5000, 12000, r.Range(0.8, 1.2), 1e9, 0, 0.4);
        }
    }

    private static void Plucks(Layer low, Layer mid, Layer high, Rng r)
    {
        var root = r.Int(36, 43);
        for (double t = 0; t < low.Seconds; t += r.Range(0.15, 0.4))
        {
            var pan = r.Range(-0.7, 0.7);
            if (r.Chance(0.4))
                low.Note(t, 1, Hz(root + Scale[r.Int(0, 4)]), 1, 2, 1, 0.4);
            mid.Note(t, 1.2, Hz(root + 24 + Scale[r.Int(0, 8)]), 1, 9, 1.2, 0.3, pan);
            high.Noise(t, 0.03, 5000, 11000, 1, 0.01, pan);
        }
    }

    private static void BrightPercussion(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(90, 160);
        for (double t = 0; t < low.Seconds; t += beat / 2)
        {
            low.Tone(t, 0.2, 80, 1, 0.08);
            mid.Note(t, 0.2, r.Range(300, 900), 1, 5, 0.8, 0.08, r.Range(-0.5, 0.5));
            high.Noise(t, 0.2, 5000, 15000, r.Range(0.6, 1), 0.06);
            high.Noise(t + beat / 4, 0.1, 7000, 16000, 0.7, 0.04);
        }
    }

    private static void Arpeggio(Layer low, Layer mid, Layer high, Rng r)
    {
        double step = r.Range(0.1, 0.2), root = r.Int(33, 41);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += step, i++)
        {
            if (i % 8 == 0)
                low.Note(t, step * 7.5, Hz(root + (i % 16 == 0 ? 0 : 5)), 1, 4, 1);
            mid.Note(t, step * 1.5, Hz(root + 24 + Scale[i * 3 % 8]), 1, 12, 1, 0.15, i % 2 - 0.5);
            high.Noise(t, 0.04, 6000, 13000, i % 4 == 2 ? 1 : 0.3, 0.02);
        }
    }

    private static void Organ(Layer low, Layer mid, Layer high, Rng r)
    {
        var root = r.Int(31, 38);
        for (double t = 0; t < low.Seconds; t += 2)
        {
            var shift = Scale[r.Int(0, 5)];
            low.Note(t, 2, Hz(root + shift), 1, 2, 1, 1e9, 0, 0.05);
            foreach (var voice in (int[])[0, 4, 7, 12])
                mid.Note(t, 2, Hz(root + 24 + shift + voice), 0.5, 6, 0.6, 1e9, r.Range(-0.4, 0.4), 0.05);
            high.Noise(t, 2, 4500, 9000, 1, 1e9, 0, 0.1);
        }
    }

    private static void SubLine(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(65, 90), root = r.Range(38, 58);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Tone(t, beat * 0.95, root * (r.Chance(0.3) ? 1.33 : 1), 1, 0.8);
            mid.Noise(t + beat / 2, 0.15, 300, 2500, 1, 0.06);
            mid.Note(t, beat, r.Range(200, 400), 0.4, 6, 1, 0.3);
            for (var i = 0; i < 4; i++)
                high.Noise(t + beat * i / 4, 0.05, 8000, 15000, r.Range(0.3, 1), 0.02);
        }
    }

    private static void ShakerAndStrings(Layer low, Layer mid, Layer high, Rng r)
    {
        var root = r.Int(38, 46);
        for (double t = 0; t < low.Seconds; t += 0.25)
        {
            high.Noise(t, 0.12, 5000, 14000, r.Range(0.5, 1), 0.05, 0.2, 0.02);
            if ((int)(t * 4) % 4 != 0)
                continue;
            low.Note(t, 1, Hz(root), 1, 2, 1, 0.6);
            for (var i = 0; i < 4; i++)
                mid.Note(t + i * 0.02, 1, Hz(root + 12 + Scale[r.Int(0, 8)]), 0.6, 10, 0.9, 0.4, r.Range(-0.6, 0.6));
        }
    }

    private static void BareTones(Layer low, Layer mid, Rng r, int count)
    {
        var notes = Enumerable.Range(0, count).Select(i => i == 0 ? r.Range(50, 120) : r.Range(200, 2000)).ToArray();
        for (double t = 0; t < low.Seconds; t += 2)
        {
            low.Tone(t, 2, notes[0], 1, count == 3 ? 0.8 : 1e9);
            foreach (var hz in notes[1..])
                mid.Tone(t, 2, hz, 1, count == 3 ? 0.8 : 1e9);
        }
    }

    private static void Waltz(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(100, 180);
        var root = r.Int(31, 39);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += beat, i++)
        {
            if (i % 3 == 0)
                low.Note(t, beat * 1.4, Hz(root + Scale[r.Int(0, 5)]), 1, 3, 1.2, 0.5);
            else
                foreach (var step in (int[])[0, 3, 7])
                    mid.Note(t, beat * 0.6, Hz(root + 24 + step), 0.5, 7, 1.1, 0.25, -0.3);
            mid.Note(t, beat, Hz(root + 36 + Scale[r.Int(0, 8)]), 0.7, 5, 1.3, 1e9, 0.3, 0.04);
            high.Noise(t, 0.15, 4500, 12000, i % 3 == 0 ? 0.4 : 1, 0.05);
        }
    }

    // Two sines, the second bending the first: bell-like spectra that no training family has.
    private static void FmKeys(Layer low, Layer mid, Layer high, Rng r)
    {
        var root = r.Int(33, 41);
        for (double t = 0; t < low.Seconds; t += 0.5)
        {
            low.Tone(t, 0.6, Hz(root + (r.Chance(0.3) ? 7 : 0)), 1, 0.5);
            for (var voice = 0; voice < 3; voice++)
            {
                double carrier = Hz(root + 24 + Scale[r.Int(0, 8)]), modulator = carrier * r.Range(1.4, 1.45), pan = r.Range(-0.5, 0.5);
                mid.Tone(t, 0.8, carrier, 1, 0.4, pan);
                for (var side = 1; side <= 3; side++)
                {
                    mid.Tone(t, 0.8, carrier + side * modulator, 0.5 / side, 0.2, pan);
                    high.Tone(t, 0.3, 4000 + side * modulator, 0.5 / side, 0.08, pan);
                }
            }
            high.Noise(t + 0.25, 0.1, 6000, 12000, 1, 0.03);
        }
    }

    private static void DroneAndShaker(Layer low, Layer mid, Layer high, Rng r)
    {
        double root = r.Range(55, 90), swell = r.Range(3, 6);
        for (double t = 0; t < low.Seconds; t += swell)
        {
            low.Note(t, swell * 1.2, root, 1, 2, 1, 1e9, 0, swell * 0.4);
            mid.Note(t, swell * 1.2, root * 4, 1, 9, 0.7, 1e9, r.Range(-0.5, 0.5), swell * 0.4);
            mid.Note(t, swell * 1.2, root * 6.02, 0.7, 6, 0.7, 1e9, r.Range(-0.5, 0.5), swell * 0.4);
        }
        for (double t = 0; t < low.Seconds; t += r.Range(0.18, 0.22))
            high.Noise(t, 0.1, 5000, 13000, r.Range(0.4, 1), 0.04, 0, 0.01);
    }

    // Two people taking turns, with pauses long enough to be measured as silence.
    private static void Dialogue(Layer low, Layer mid, Layer high, Rng r)
    {
        double[] voices = [r.Range(95, 130), r.Range(180, 230)];
        var who = 0;
        for (double t = 0; t < low.Seconds; t += r.Range(0.3, 1.6), who ^= 1)
            for (var end = t + r.Range(2, 5); t < end;)
                Syllable(low, mid, high, r, voices[who], ref t);
    }

    private static void Hits(Layer low, Layer mid, Layer high, Rng r)
    {
        for (double t = 0; t < low.Seconds; t += r.Range(0.12, 0.5))
        {
            var amp = r.Range(0.3, 1);
            low.Tone(t, 0.3, r.Range(55, 110), amp, 0.06, 0, 0.001);
            mid.Noise(t, 0.2, 300, 2500, amp, 0.04, r.Range(-0.5, 0.5), 0.001);
            high.Noise(t, 0.1, 5000, 15000, amp, 0.02, 0, 0.001);
        }
    }

    private static void BassSolo(Layer low, Layer mid, Layer high, Rng r)
    {
        var root = r.Int(28, 36);
        for (double t = 0; t < low.Seconds;)
        {
            var length = r.Range(0.2, 0.6);
            var hz = Hz(root + Scale[r.Int(0, 6)]);
            low.Note(t, length, hz, 1, 2, 0.8, 0.5);
            mid.Note(t, length, hz * 4, 1, 12, 0.8, 0.2);
            high.Noise(t, 0.04, 4500, 9000, 1, 0.01);
            t += length;
        }
    }

    private static void Cymbals(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(100, 200);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += beat, i++)
        {
            high.Noise(t, beat * 1.5, 4500, 16000, i % 4 == 0 ? 1 : 0.5, 0.35, 0.3);
            low.Tone(t, 0.2, 65, i % 2 == 0 ? 1 : 0.4, 0.07);
            mid.Noise(t + beat / 2, 0.15, 400, 2800, r.Range(0.3, 1), 0.06);
            mid.Note(t, beat, 440 * Math.Pow(2, r.Int(-6, 6) / 12.0), 0.4, 5, 1, 0.3);
        }
    }

    private static void Brass(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(70, 120), root = r.Int(30, 38);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            var shift = Scale[r.Int(0, 6)];
            low.Note(t, beat * 0.8, Hz(root + shift), 1, 3, 0.8, 1e9, 0, 0.04);
            foreach (var voice in (int[])[0, 4, 7])
                mid.Note(t, beat * 0.8, Hz(root + 24 + shift + voice), 0.6, 11, 0.5, 1.2, r.Range(-0.5, 0.5), 0.05);
            high.Noise(t, beat * 0.5, 4200, 8000, r.Range(0.5, 1), 0.2, 0, 0.04);
        }
    }

    private static void Marimba(Layer low, Layer mid, Layer high, Rng r)
    {
        double step = r.Range(0.14, 0.24), root = r.Int(36, 44);
        for (double t = 0; t < low.Seconds; t += step)
        {
            var hz = Hz(root + 12 + Scale[r.Int(0, 8)]);
            if (r.Chance(0.35))
                low.Tone(t, 0.8, Hz(root + Scale[r.Int(0, 3)]), 1, 0.35);
            mid.Tone(t, 0.6, hz * 2, 1, 0.2, 0.3);
            mid.Tone(t, 0.2, hz * 7.9, 0.4, 0.05, 0.3);
            high.Noise(t, 0.02, 4500, 10000, 1, 0.006);
        }
    }

    private static void Strum(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(90, 130), root = r.Int(38, 45);
        for (double t = 0; t < low.Seconds; t += beat / 2)
        {
            low.Note(t, 0.5, Hz(root), r.Chance(0.5) ? 1 : 0.4, 2, 1, 0.3);
            for (var s = 0; s < 5; s++)
                mid.Note(t + s * 0.008, 0.6, Hz(root + 12 + s * 5), r.Range(0.4, 0.8), 14, 0.9, 0.25, s * 0.2 - 0.4);
            high.Noise(t, 0.09, 4500, 12000, r.Range(0.5, 1), 0.03);
        }
    }

    private static void VoiceOverBeat(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(80, 100), voice = r.Range(95, 160), kick = r.Range(48, 60);
        for (double t = 0; t < low.Seconds; t += beat * 2)
        {
            low.Tone(t, 0.4, kick, 3, 0.18);
            low.Tone(t + beat * 0.75, 0.3, kick, 2, 0.15);
            mid.Noise(t + beat, 0.2, 400, 3000, 2, 0.06);
            for (var i = 0; i < 8; i++)
                high.Noise(t + beat * i / 4, 0.05, 7000, 15000, r.Range(0.4, 1), 0.02);
        }
        for (double t = 0; t < low.Seconds; t += r.Range(0, 0.15))
            Syllable(low, mid, high, r, voice, ref t);
    }

    private static void SnareAndSynth(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(85, 125), root = r.Int(29, 37);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += beat, i++)
        {
            for (var n = 0; n < 4; n++)
                low.Note(t + n * beat / 4, beat / 4, Hz(root), 1, 3, 1, 0.3);
            mid.Note(t, beat, Hz(root + 24 + Scale[i / 4 % 4]), 0.6, 14, 1, 1e9, r.Range(-0.6, 0.6), 0.03);
            if (i % 2 == 0)
                continue;
            mid.Noise(t, 0.3, 300, 3000, 1.5, 0.09);
            high.Noise(t, 0.35, 4500, 13000, 1, 0.1);
        }
    }

    private static void BowedStrings(Layer low, Layer mid, Layer high, Rng r)
    {
        for (var voice = 0; voice < 4; voice++)
        {
            double root = 38 + voice * 9 + r.Int(0, 4), pan = voice * 0.3 - 0.45;
            for (double t = 0; t < low.Seconds;)
            {
                double length = r.Range(0.5, 2), hz = Hz(root + Scale[r.Int(0, 6)]);
                (voice == 0 ? low : mid).Note(t, length, hz, 1, voice == 0 ? 2 : 10, 0.9, 1e9, pan, 0.12);
                high.Noise(t, length, 4000, 8000, 0.5, 1e9, pan, 0.12);
                t += length;
            }
        }
    }

    private static void LongKicks(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(65, 80), kick = r.Range(42, 58);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Tone(t, beat * 1.4, kick * (r.Chance(0.25) ? 1.2 : 1), 1, 0.6);
            mid.Noise(t + beat / 2, 0.2, 500, 3000, 1, 0.07);
            mid.Note(t, beat * 0.5, r.Range(300, 600), 0.5, 5, 1.2, 0.2);
            for (var i = 0; i < 6; i++)
                high.Noise(t + beat * i / 6, 0.04, 7500, 15000, r.Range(0.3, 1), 0.015);
        }
    }

    private static void OffbeatBass(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(68, 82), root = r.Int(29, 36);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Note(t + beat * 0.25, beat * 0.7, Hz(root + Scale[r.Int(0, 4)]), 1, 2, 1.4, 0.7);
            foreach (var step in (int[])[0, 3, 7])
                mid.Note(t + beat / 2, 0.15, Hz(root + 29 + step), 0.7, 8, 0.8, 0.06, 0.4);
            high.Noise(t + beat / 2, 0.08, 5000, 11000, 1, 0.03);
        }
    }

    private static void OpenHats(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(120, 140);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Tone(t, 0.25, 52, 1, 0.1);
            high.Noise(t + beat / 2, beat / 2, 5500, 16000, 1, 0.12);
            high.Noise(t + beat / 4, 0.06, 7000, 16000, 0.5, 0.02);
            mid.Note(t + beat / 2, 0.25, r.Range(250, 700), 1, 7, 0.9, 0.1, r.Range(-0.4, 0.4));
        }
    }

    private static void Tambourine(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(95, 135), root = r.Int(40, 47);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            for (var i = 0; i < 4; i++)
                high.Noise(t + beat * i / 4, 0.12, 6000, 15000, i == 2 ? 1 : 0.4, 0.05, 0.3, 0.004);
            low.Note(t, beat * 0.8, Hz(root), 1, 2, 1.2, 0.4);
            for (var i = 0; i < 3; i++)
                mid.Note(t, beat, Hz(root + 12 + i * 4), 0.6, 9, 1, 0.5, i * 0.4 - 0.4);
        }
    }
}
