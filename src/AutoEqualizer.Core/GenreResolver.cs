using System.Collections.Concurrent;
using System.Text.Json;

namespace AutoEqualizer.Core;

/// <summary>
/// The outcome of a genre lookup. <see cref="Genre"/> is null when no source recognised the song, or when one couldn't
/// be asked: then <see cref="Failed"/> is true and nobody knows whether the song has a genre.
/// </summary>
public sealed record GenreResult(Genre? Genre, IReadOnlyList<GenreTag> Tags, bool FromCache = false, bool Failed = false)
{
    public string Describe() => Tags.Count == 0
        ? "no genre info found"
        : string.Join(", ", Tags.OrderByDescending(t => t.Weight).Select(t => t.Name).Distinct().Take(4));
}

/// <summary>
/// Looks sources up in tiers: the first tier whose labels give a recognised genre wins; within a tier, sources
/// run in parallel and their labels are combined. Answers are remembered on disk.
/// </summary>
public sealed class GenreResolver
{
    private readonly IReadOnlyList<IReadOnlyList<IGenreSource>> _tiers;
    private readonly string? _cachePath;
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new();
    private readonly TimeSpan _timeout;

    public GenreResolver(IReadOnlyList<IGenreSource> sources, string? cachePath = null, TimeSpan? timeout = null)
        : this([sources], cachePath, timeout)
    {
    }

    public GenreResolver(IReadOnlyList<IReadOnlyList<IGenreSource>> tiers, string? cachePath = null, TimeSpan? timeout = null)
    {
        _tiers = tiers;
        _cachePath = cachePath;
        _timeout = timeout ?? TimeSpan.FromSeconds(8);
        LoadCache();
    }

    /// <summary>Errors from individual sources, for the status line. Never thrown.</summary>
    public event Action<string, Exception>? SourceFailed;

    public async Task<GenreResult> ResolveAsync(TrackInfo track, CancellationToken ct = default)
    {
        if (track.IsEmpty) return new GenreResult(null, []);

        if (_cache.TryGetValue(track.CacheKey, out var hit))
            return new GenreResult(hit.Genre, hit.Tags.Select(t => new GenreTag(t)).ToList(), FromCache: true);

        var allTags = new List<GenreTag>();
        Genre? genre = null;
        var failed = false;
        IReadOnlyList<GenreTag> tags = [];
        foreach (var tier in _tiers)
        {
            (tags, var tierFailed) = await LookUpTierAsync(tier, track, ct);
            failed |= tierFailed;
            allTags.AddRange(tags);
            genre = GenreClassifier.Classify(tags);
            if (genre is not null) break;
        }
        if (genre is null) tags = allTags;

        // Only remember real answers, so a network hiccup doesn't stick a song on Flat forever.
        if (genre is not null)
        {
            _cache[track.CacheKey] = new CacheEntry(genre.Value, tags.Select(t => t.Name).Distinct().ToList());
            SaveCache();
        }
        return new GenreResult(genre, tags, Failed: failed && genre is null);
    }

    private async Task<(IReadOnlyList<GenreTag> Tags, bool Failed)> LookUpTierAsync(IReadOnlyList<IGenreSource> tier, TrackInfo track, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        var results = await Task.WhenAll(tier.Select(async source =>
        {
            try
            {
                return (Tags: await source.GetTagsAsync(track, timeout.Token), Failed: false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                SourceFailed?.Invoke(source.Name, ex);
                return (Tags: (IReadOnlyList<GenreTag>)[], Failed: true);
            }
        }));
        ct.ThrowIfCancellationRequested();
        return (results.SelectMany(r => r.Tags).ToList(), results.Any(r => r.Failed));
    }

    /// <summary>Forgets every remembered genre, in memory and on disk.</summary>
    public void ClearCache()
    {
        _cache.Clear();
        if (_cachePath is not null && File.Exists(_cachePath)) File.Delete(_cachePath);
    }

    private void LoadCache()
    {
        if (_cachePath is null || !File.Exists(_cachePath)) return;
        try
        {
            var entries = JsonSerializer.Deserialize<Dictionary<string, CacheEntry>>(File.ReadAllText(_cachePath));
            foreach (var (k, v) in entries ?? []) _cache[k] = v;
        }
        catch (Exception)
        {
            // Start with an empty cache if the file is unreadable.
        }
    }

    private void SaveCache()
    {
        if (_cachePath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(_cache));
        }
        catch (Exception)
        {
            // The cache is only an optimisation.
        }
    }

    private sealed record CacheEntry(Genre Genre, List<string> Tags);
}
