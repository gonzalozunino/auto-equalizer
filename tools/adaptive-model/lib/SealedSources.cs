/// <summary>The ten written families of <see cref="Split.SealedWritten"/>.</summary>
internal static partial class Sources
{
    private static void Choir(Layer low, Layer mid, Layer high, Rng r)
    {
        var root = r.Int(36, 43);
        for (double t = 0; t < low.Seconds;)
        {
            double length = r.Range(1.5, 3.5);
            var shift = Scale[r.Int(0, 5)];
            low.Note(t, length, Hz(root + shift), 1, 2, 1.2, 1e9, 0, 0.2);
            foreach (var voice in (int[])[0, 7, 12, 16])
                for (var singer = 0; singer < 2; singer++)
                    mid.Note(t, length, Hz(root + 12 + shift + voice) * r.Range(0.995, 1.005), 0.5, 8, 0.8, 1e9, r.Range(-0.8, 0.8), 0.2);
            high.Noise(t, 0.4, 4000, 9000, 1, 1e9, 0, 0.1);
            t += length;
        }
    }

    private static void BanjoRoll(Layer low, Layer mid, Layer high, Rng r)
    {
        double step = r.Range(0.09, 0.14), root = r.Int(38, 45);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += step, i++)
        {
            if (i % 4 == 0)
                low.Note(t, 0.4, Hz(root), 1, 2, 1, 0.15);
            mid.Note(t, 0.3, Hz(root + 24 + Scale[r.Int(0, 8)]), 1, 14, 0.6, 0.09, i % 3 * 0.3 - 0.3, 0.001);
            high.Noise(t, 0.02, 4500, 11000, r.Range(0.5, 1), 0.007);
        }
    }

    private static void PianoBallad(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(60, 85), root = r.Int(33, 41);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            var strength = r.Range(0.4, 1);
            if (r.Chance(0.5))
                low.Note(t, beat * 3, Hz(root + Scale[r.Int(0, 5)]), strength, 3, 1.2, 1.2);
            for (var n = 0; n < 3; n++)
                mid.Note(t + n * beat / 3, beat * 2, Hz(root + 24 + Scale[r.Int(0, 8)]), strength, 7, 1.5, 0.8, r.Range(-0.3, 0.3));
            high.Noise(t, 0.05, 4000, 7000, strength, 0.015);
        }
    }

    private static void Brushes(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(100, 170), root = r.Int(29, 37);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += beat, i++)
        {
            low.Note(t, beat * 0.95, Hz(root + Scale[r.Int(0, 8)]), 1, 3, 1.1, 0.6);
            high.Noise(t, beat * 0.9, 4000, 10000, 0.4, 1e9, -0.2, beat * 0.3);
            high.Noise(t + (i % 2 == 0 ? 0 : beat * 0.66), 0.2, 6000, 13000, 1, 0.07, 0.3);
            if (r.Chance(0.4))
                foreach (var step in (int[])[0, 4, 10])
                    mid.Note(t + beat * 0.66, beat, Hz(root + 27 + step), 0.6, 6, 1.2, 0.4, 0.4);
        }
    }

    private static void ChipMelody(Layer low, Layer mid, Layer high, Rng r)
    {
        double step = r.Range(0.1, 0.16), root = r.Int(33, 40);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += step, i++)
        {
            // Square waves: odd harmonics only.
            for (var h = 1; h <= 15; h += 2)
            {
                if (h <= 3)
                    low.Tone(t, step * 0.9, Hz(root + (i / 8 % 2 == 0 ? 0 : 5)) * h, 1.0 / h, 1e9, 0, 0.002);
                mid.Tone(t, step * 0.9, Hz(root + 24 + Scale[i * 5 % 8]) * h, 1.0 / h, 1e9, 0, 0.002);
            }
            if (i % 2 == 1)
                high.Noise(t, 0.05, 5000, 14000, i % 4 == 3 ? 1 : 0.4, 0.02);
        }
    }

    private static void RadioHost(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(90, 115), root = r.Int(34, 41), voice = r.Range(90, 200);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Note(t, beat * 0.7, Hz(root), 0.7, 2, 1, 0.3);
            mid.Note(t, beat * 2, Hz(root + 24 + Scale[r.Int(0, 8)]), 0.2, 8, 1, 0.5, 0.6);
            high.Noise(t + beat / 2, 0.06, 6000, 13000, 0.4, 0.02);
        }
        for (double t = 0; t < low.Seconds; t += r.Range(0, 0.4))
            for (var end = t + r.Range(1, 4); t < end;)
                Syllable(low, mid, high, r, voice, ref t);
    }

    private static void RollingSub(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(124, 140), hz = r.Range(43, 60);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Tone(t, 0.2, 50, 1.4, 0.09);
            for (var n = 1; n < 4; n++)
                low.Tone(t + n * beat / 4, beat / 4, hz, 0.9, 0.2);
            mid.Noise(t + beat / 2, 0.1, 600, 3000, 0.8, 0.04, r.Range(-0.6, 0.6));
            mid.Note(t, beat * 0.4, r.Range(200, 260), 0.5, 6, 0.9, 0.08);
            high.Noise(t + beat / 2, 0.07, 8000, 15000, 1, 0.03);
        }
    }

    private static void SlapBass(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(95, 120), root = r.Int(28, 35);
        for (double t = 0; t < low.Seconds; t += beat / 2)
        {
            if (r.Chance(0.2))
                continue;
            var hz = Hz(root + (r.Chance(0.3) ? 12 : 0) + Scale[r.Int(0, 4)]);
            low.Note(t, beat * 0.4, hz, 1, 2, 0.8, 0.25);
            mid.Note(t, 0.15, hz * 5, 1, 9, 0.5, 0.05, 0, 0.001);
            high.Noise(t, 0.03, 4500, 12000, r.Range(0.4, 1), 0.008);
        }
    }

    private static void Glockenspiel(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(100, 150), root = r.Int(36, 43);
        for (double t = 0; t < low.Seconds; t += beat)
        {
            low.Note(t, beat, Hz(root), 1, 2, 1, 0.4);
            mid.Note(t, beat, Hz(root + 24 + Scale[r.Int(0, 8)]), 1, 5, 1, 0.3, -0.3);
            for (var n = 0; n < 2; n++)
            {
                var hz = r.Range(4200, 7500);
                high.Tone(t + n * beat / 2, 0.6, hz, 0.6, 0.2, 0.4, 0.001);
                high.Noise(t + n * beat / 2, 0.06, 7000, 16000, 1, 0.025);
            }
        }
    }

    private static void CrashHeavy(Layer low, Layer mid, Layer high, Rng r)
    {
        double beat = 60 / r.Range(150, 200), root = r.Int(38, 44);
        var i = 0;
        for (double t = 0; t < low.Seconds; t += beat, i++)
        {
            if (i % 2 == 0)
                high.Noise(t, beat * 2, 4500, 15000, r.Range(0.7, 1), 0.5);
            low.Tone(t, 0.15, 60, 1, 0.06);
            low.Note(t, beat, Hz(root), 0.6, 2, 1);
            mid.Note(t, beat, Hz(root + 12), 0.8, 14, 0.4, 1e9, -0.5);
            mid.Note(t, beat, Hz(root + 19), 0.8, 14, 0.4, 1e9, 0.5);
            if (i % 2 == 1)
                mid.Noise(t, 0.2, 400, 3000, 1.5, 0.07);
        }
    }
}
