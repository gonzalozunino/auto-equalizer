/// <summary>
/// Makes families from a seed: which patterns play the lows, mids and highs, how fast, how long the notes ring and how
/// loud each part usually is. Ten written families are too few to tell a good rule from a lucky one.
/// </summary>
internal static class FamilyGenerator
{
    /// <summary>Of 20 families, 14 are balanced, 3 bass-heavy and 3 bright on purpose.</summary>
    public static Family[] Create(Split split, int count) => [.. Enumerable.Range(0, count).Select(i =>
    {
        var random = new Rng((ulong)split * 1_000_003 + (ulong)i * 7_919 + 101);
        var intent = (i % 20) switch { < 14 => Intent.Balanced, < 17 => Intent.LowLed, _ => Intent.BrightLed };
        // The ranges cover the levels of the families written for the first two experiments.
        var (low, high) = intent switch
        {
            Intent.LowLed => (random.Range(7, 9), random.Range(-15, -11)),
            Intent.BrightLed => (random.Range(-5, -1), random.Range(-4, -2)),
            _ => (random.Range(-8, 3), random.Range(-18, -9)),
        };
        return new Family($"{split} {i + 1}", split, intent, low, high, Recipe(random));
    })];

    private static Action<Layer, Layer, Layer, Rng> Recipe(Rng random)
    {
        double tempo = random.Range(65, 170), ring = random.Range(0.05, 0.9), rolloff = random.Range(0.5, 1.5);
        double hatRing = random.Range(0.008, 0.25), hatFrom = random.Range(4000, 7500), hatTo = random.Range(9000, 16000);
        int lowKind = random.Int(0, 5), midKind = random.Int(0, 6), highKind = random.Int(0, 5), harmonics = random.Int(4, 14);
        var kick = random.Range(44, 68);
        return (low, mid, high, r) =>
        {
            double beat = 60 / (tempo * r.Range(0.9, 1.1)), root = r.Range(41, 98), width = r.Range(0, 0.7);
            double Step() => Math.Pow(2, new[] { 0, 2, 3, 5, 7, 9, 10, 12 }[r.Int(0, 8)] / 12.0);
            for (double t = 0; t < low.Seconds; t += beat)
            {
                switch (lowKind)
                {
                    case 0: // Long notes.
                        low.Note(t, beat, root, 1, 2, 1, 1e9, 0, 0.03);
                        break;
                    case 1: // A drum on every beat.
                        low.Tone(t, 0.4, kick, 1, 0.04 + ring * 0.2);
                        break;
                    case 2: // A drum and a bass that answers.
                        low.Tone(t, 0.3, kick, 1.3, 0.09);
                        low.Note(t + beat / 2, beat / 2, root * Step(), 1, 3, 1.2, 0.4);
                        break;
                    case 3: // A walking line.
                        low.Note(t, beat * 0.95, root * Step(), r.Range(0.6, 1), 3, 1.1, 0.5);
                        break;
                    default: // Sparse hits.
                        if (r.Chance(0.5))
                            low.Note(t, beat * 1.5, root * Step(), 1, 2, 1, 0.1 + ring);
                        break;
                }
                switch (midKind)
                {
                    case 0: // Held chords.
                        foreach (var interval in (double[])[1, 1.26, 1.5])
                            mid.Note(t, beat, root * 4 * interval, 0.5, harmonics, rolloff, 1e9, r.Range(-width, width), 0.03);
                        break;
                    case 1: // Short chords.
                        foreach (var interval in (double[])[1, 1.19, 1.5])
                            mid.Note(t + beat / 2, beat / 2, root * 4 * interval, 0.5, harmonics, rolloff, ring * 0.3 + 0.03, width);
                        break;
                    case 2: // Fast single notes.
                        for (var n = 0; n < 4; n++)
                            mid.Note(t + n * beat / 4, beat / 2, root * 4 * Step(), r.Range(0.5, 1), harmonics, rolloff, ring * 0.4 + 0.03, n % 2 == 0 ? width : -width);
                        break;
                    case 3: // A melody over noise bursts.
                        mid.Note(t, beat, root * 6 * Step(), 0.7, harmonics, rolloff, 1e9, 0, 0.03);
                        mid.Noise(t + beat / 2, 0.25, 350, 2800, 1, 0.03 + ring * 0.1);
                        break;
                    case 4: // Noise with a moving centre.
                        var centre = r.Range(400, 1500);
                        mid.Noise(t, beat * 1.2, centre * 0.6, centre * 1.8, r.Range(0.6, 1), 1e9, r.Range(-width, width), beat * 0.2);
                        break;
                    default: // Notes that slide between strong and weak harmonics, a little like a voice.
                        double hz = root * 2 * Step(), formant = r.Range(400, 1800);
                        for (var h = 1; h <= 16 && h * hz < 3400; h++)
                            mid.Tone(t, beat * 0.8, h * hz, 0.1 / h + Math.Exp(-Math.Pow((h * hz - formant) / 250, 2)), 1e9, 0, 0.04);
                        break;
                }
                var hits = highKind switch { 0 => 2, 1 => 4, 2 => 1, 3 => 3, _ => 1 };
                for (var n = 0; n < hits; n++)
                {
                    var at = t + (highKind == 2 ? beat / 2 : n * beat / hits);
                    if (highKind == 4) // Steady breath or hiss.
                        high.Noise(at, beat * 1.1, hatFrom, hatTo, r.Range(0.5, 1), 1e9, 0, beat * 0.1);
                    else
                        high.Noise(at, Math.Min(beat, hatRing * 5), hatFrom, hatTo, n == 0 ? 1 : r.Range(0.3, 0.8), hatRing, width / 2);
                }
            }
        };
    }
}
