using AutoEqualizer.Core;

namespace ContinuousLearning;

/// <summary>A made-up listener: what they saved, oldest first, and what they really wanted at the time of each save.</summary>
/// <param name="Wanted">The change in dB, per band, wanted on an untouched genre preset after save number n (from 0).</param>
internal sealed record Listener(IReadOnlyList<Saved> Saves, Func<int, Genre, double[]> Wanted);

internal enum Role
{
    /// <summary>One taste for every genre, shown by saves in at least two genres. Must not get meaningfully worse.</summary>
    Shared,

    /// <summary>Anything that shouldn't spread to genres the listener never edited, or shouldn't be learned at all.</summary>
    Trap,

    /// <summary>One taste for every genre, but every save is in one genre. Looks the same as a genre-only taste.</summary>
    Ambiguous,
}

internal sealed record Family(string Name, Role Role, Func<Random, Listener> Make);

/// <summary>
/// The scenarios. Development ones were free to look at while tuning. Held-out ones use other taste shapes, other
/// noise and other habits, and were written before the candidate existed.
/// </summary>
internal static class Listeners
{
    private const int Bands = 10;
    private static readonly double[] Nothing = new double[Bands];

    public static IReadOnlyList<Family> Development { get; } =
    [
        new("shared, four genres", Role.Shared, r =>
        {
            var taste = Regions(r);
            var genres = Pick(r, 4);
            return Fixed(_ => taste, Many(12, () => Edit(r, genres[r.Next(4)], taste)));
        }),
        new("shared, one genre dominates", Role.Shared, r =>
        {
            var taste = Regions(r);
            var genres = Pick(r, 3);
            return Fixed(_ => taste, Many(12, () => Edit(r, genres[r.NextDouble() < 0.6 ? 0 : 1 + r.Next(2)], taste)));
        }),
        new("shared, 20% accidental saves", Role.Shared, r =>
        {
            var taste = Regions(r);
            var genres = Pick(r, 4);
            return Fixed(_ => taste, Many(12, () => Edit(r, genres[r.Next(4)], r.NextDouble() < 0.2 ? Regions(r) : taste)));
        }),
        new("shared, sparse", Role.Shared, r =>
        {
            var taste = Regions(r);
            var genres = Pick(r, 3);
            var n = 0;
            return Fixed(_ => taste, Many(4, () => Edit(r, genres[n++ % 3], taste)));
        }),
        new("shared, flips after 8 saves", Role.Shared, r =>
        {
            var before = Regions(r);
            var after = before.Select(x => -x).ToArray();
            var genres = Pick(r, 3);
            var n = 0;
            return new Listener(Many(20, () => Edit(r, genres[r.Next(3)], n++ < 8 ? before : after)),
                (save, _) => save < 8 ? before : after);
        }),
        new("shared, but all saves in one genre", Role.Ambiguous, r =>
        {
            var taste = Regions(r);
            var genre = Pick(r, 1)[0];
            return Fixed(_ => taste, Many(8, () => Edit(r, genre, taste)));
        }),
        new("one genre only", Role.Trap, r =>
        {
            var taste = Regions(r);
            var genre = Pick(r, 1)[0];
            return Fixed(g => g == genre ? taste : Nothing, Many(8, () => Edit(r, genre, taste)));
        }),
        new("each genre its own taste", Role.Trap, r =>
        {
            var genres = Pick(r, 3);
            var tastes = genres.ToDictionary(g => g, _ => Regions(r));
            return Fixed(g => tastes.GetValueOrDefault(g, Nothing), Many(12, () =>
            {
                var genre = genres[r.Next(3)];
                return Edit(r, genre, tastes[genre]);
            }));
        }),
        new("two genres want opposites", Role.Trap, r =>
        {
            var taste = Regions(r);
            var opposite = taste.Select(x => -x).ToArray();
            var genres = Pick(r, 2);
            return Fixed(g => g == genres[0] ? taste : g == genres[1] ? opposite : Nothing, Many(12, () =>
            {
                var first = r.NextDouble() < 0.65;
                return Edit(r, genres[first ? 0 : 1], first ? taste : opposite);
            }));
        }),
        new("one unusual song saved repeatedly", Role.Trap, r =>
        {
            var genre = Pick(r, 1)[0];
            var burst = Edit(r, genre, Regions(r));
            var others = Many(r.Next(0, 5), () => Edit(r, Pick(r, 1)[0], Regions(r)));
            return Fixed(_ => Nothing, [.. Enumerable.Repeat(burst, r.Next(3, 6)), .. others]);
        }),
        new("no taste, random saves", Role.Trap, r =>
        {
            var genres = Pick(r, 4);
            return Fixed(_ => Nothing, Many(12, () => Edit(r, genres[r.Next(4)], Regions(r))));
        }),
        new("up and down in turns", Role.Trap, r =>
        {
            var taste = Regions(r);
            var opposite = taste.Select(x => -x).ToArray();
            var genres = Pick(r, 3);
            var n = 0;
            return Fixed(_ => Nothing, Many(12, () => Edit(r, genres[r.Next(3)], n++ % 2 == 0 ? taste : opposite)));
        }),
        new("shared, custom presets only", Role.Ambiguous, r =>
        {
            var taste = Regions(r);
            return Fixed(_ => taste, Many(8, () => Edit(r, null, taste)));
        }),
    ];

    public static IReadOnlyList<Family> HeldOut { get; } =
    [
        new("shared with small differences by genre", Role.Shared, r =>
        {
            var taste = Curve(r);
            var own = GenreInfo.All.ToDictionary(g => g, _ => taste.Select(x => x + 0.25 * Heavy(r)).ToArray());
            var habit = Habit(r, 6);
            return Fixed(g => own[g], Many(14, () => { var g = habit(); return Save(r, g, own[g]); }));
        }),
        new("shared, except one genre wants the opposite", Role.Shared, r =>
        {
            var taste = Curve(r);
            var opposite = taste.Select(x => -x).ToArray();
            var genres = Pick(r, 5);
            var n = 0;
            return Fixed(g => g == genres[4] ? opposite : taste, Many(14, () =>
                n++ % 5 == 3 ? Save(r, genres[4], opposite) : Save(r, genres[r.Next(4)], taste)));
        }),
        new("shared, two favorite genres", Role.Shared, r =>
        {
            var taste = Curve(r);
            var genres = Pick(r, 2);
            return Fixed(_ => taste, Many(10, () => Save(r, genres[r.NextDouble() < 0.75 ? 0 : 1], taste)));
        }),
        new("shared, sparse and slow", Role.Shared, r =>
        {
            var taste = Curve(r);
            return Fixed(_ => taste, Many(r.Next(3, 6), () => Save(r, Pick(r, 1)[0], taste)));
        }),
        new("shared, partly on custom presets", Role.Shared, r =>
        {
            var taste = Curve(r);
            var habit = Habit(r, 4);
            return Fixed(_ => taste, Many(12, () => Save(r, r.NextDouble() < 0.4 ? null : habit(), taste)));
        }),
        new("shared, interrupted by an opposite burst", Role.Shared, r =>
        {
            var taste = Curve(r);
            var habit = Habit(r, 5);
            var burst = Save(r, Pick(r, 1)[0], taste.Select(x => -x).ToArray());
            return Fixed(_ => taste,
                [.. Many(5, () => Save(r, habit(), taste)), burst, burst, burst, .. Many(5, () => Save(r, habit(), taste))]);
        }),
        new("shared, slides slowly to the opposite", Role.Shared, r =>
        {
            var taste = Curve(r);
            var habit = Habit(r, 5);
            double[] At(int save) => taste.Select(x => x * (1 - 2 * save / 23.0)).ToArray();
            var saves = new List<Saved>();
            var wanted = new List<double[]>();
            for (var i = 0; i < 24; i++)
                if (TrySave(r, habit(), At(i)) is { } save)
                {
                    saves.Add(save);
                    wanted.Add(At(i));
                }
            return new Listener(saves, (save, _) => wanted[save]);
        }),
        new("shared, but one genre is all they edit", Role.Ambiguous, r =>
        {
            var taste = Curve(r);
            var genre = Pick(r, 1)[0];
            return Fixed(_ => taste, Many(10, () => Save(r, genre, taste)));
        }),
        new("one genre, slips in others", Role.Trap, r =>
        {
            var taste = Curve(r);
            var genre = Pick(r, 1)[0];
            return Fixed(g => g == genre ? taste : Nothing, Many(12, () =>
                r.NextDouble() < 0.75 ? Save(r, genre, taste) : Save(r, Pick(r, 1)[0], Curve(r))));
        }),
        new("two related genres, nothing elsewhere", Role.Trap, r =>
        {
            var taste = Curve(r);
            Genre[] pair = r.Next(3) switch
            {
                0 => [Genre.Rock, Genre.Metal],
                1 => [Genre.HipHop, Genre.RnB],
                _ => [Genre.Jazz, Genre.Acoustic],
            };
            return Fixed(g => pair.Contains(g) ? taste : Nothing, Many(12, () => Save(r, pair[r.Next(2)], taste)));
        }),
        new("two genres against a third", Role.Trap, r =>
        {
            var taste = Curve(r);
            var opposite = taste.Select(x => -x).ToArray();
            var genres = Pick(r, 3);
            return Fixed(g => g == genres[2] ? opposite : genres.Contains(g) ? taste : Nothing, Many(12, () =>
            {
                var which = r.Next(3);
                return Save(r, genres[which], which == 2 ? opposite : taste);
            }));
        }),
        new("duplicate bursts in two genres", Role.Trap, r =>
        {
            var genres = Pick(r, 2);
            var saves = genres.SelectMany(g => Enumerable.Repeat(Save(r, g, Curve(r)), r.Next(3, 6))).ToArray();
            return Fixed(_ => Nothing, saves);
        }),
        new("no taste, erratic saves", Role.Trap, r =>
        {
            var habit = Habit(r, 6);
            return Fixed(_ => Nothing, Many(14, () => Save(r, habit(), Curve(r))));
        }),
        new("moods: runs of one, then the opposite", Role.Trap, r =>
        {
            var taste = Curve(r);
            var habit = Habit(r, 4);
            var saves = new List<Saved>();
            for (var sign = 1; saves.Count < 14; sign = -sign)
                saves.AddRange(Many(r.Next(1, 4), () => Save(r, habit(), taste.Select(x => sign * x).ToArray())));
            return Fixed(_ => Nothing, saves.Take(14).ToArray());
        }),
    ];

    // Development: whole regions of the EQ, whole-dB sliders, bell-shaped noise.

    private static readonly int[][] RegionBands = [[0, 1, 2], [3, 4, 5], [6, 7], [8, 9]];

    private static double[] Regions(Random r)
    {
        var taste = new double[Bands];
        foreach (var region in RegionBands.OrderBy(_ => r.Next()).Take(1 + r.Next(2)))
        {
            var amount = (1 + r.NextDouble()) * (r.Next(2) == 0 ? 1 : -1);
            foreach (var band in region) taste[band] = amount;
        }
        return taste;
    }

    private static Saved Edit(Random r, Genre? genre, double[] wanted)
    {
        while (true)
        {
            var change = wanted.Select(x => x != 0 && r.NextDouble() < 0.8 ? Math.Round(x + 0.4 * Bell(r)) : 0).ToArray();
            if (r.NextDouble() < 0.1) change[r.Next(Bands)] += r.Next(2) == 0 ? 1 : -1;
            if (ReferenceEstimator.Measure(genre, change) is { } saved) return saved;
        }
    }

    // Held out: tilts, bumps and dips of any width, some changes in tenths of a dB, noise with long tails.

    private static double[] Curve(Random r)
    {
        var size = (1 + 1.5 * r.NextDouble()) * (r.Next(2) == 0 ? 1 : -1);
        if (r.Next(3) == 0) return Enumerable.Range(0, Bands).Select(i => size * (i - 4.5) / 4.5).ToArray();
        double center = r.NextDouble() * 9, width = 0.4 + 1.6 * r.NextDouble();
        return Enumerable.Range(0, Bands).Select(i => size * Math.Exp(-(i - center) * (i - center) / (2 * width * width))).ToArray();
    }

    private static Saved? TrySave(Random r, Genre? genre, double[] wanted)
    {
        var fine = r.NextDouble() < 0.3;
        var change = wanted.Select(x => r.NextDouble() < 0.75 ? Math.Round(x + 0.35 * Heavy(r), fine ? 1 : 0) : 0).ToArray();
        return ReferenceEstimator.Measure(genre, change);
    }

    private static Saved Save(Random r, Genre? genre, double[] wanted)
    {
        while (true)
            if (TrySave(r, genre, wanted) is { } saved) return saved;
    }

    /// <summary>A few genres, each played half as often as the one before.</summary>
    private static Func<Genre> Habit(Random r, int count)
    {
        var genres = Pick(r, count);
        return () =>
        {
            var i = 0;
            while (i < count - 1 && r.Next(2) == 0) i++;
            return genres[i];
        };
    }

    private static double Bell(Random r) =>
        Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    private static double Heavy(Random r) => -Math.Log(1 - r.NextDouble()) * (r.Next(2) == 0 ? 1 : -1);

    private static Genre[] Pick(Random r, int count) => GenreInfo.All.OrderBy(_ => r.Next()).Take(count).ToArray();

    private static Saved[] Many(int count, Func<Saved> make)
    {
        var saves = new Saved[count];
        for (var i = 0; i < count; i++) saves[i] = make();
        return saves;
    }

    private static Listener Fixed(Func<Genre, double[]> wanted, IReadOnlyList<Saved> saves) => new(saves, (_, genre) => wanted(genre));
}
