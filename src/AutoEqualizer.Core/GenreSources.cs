using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoEqualizer.Core;

/// <summary>An online service that can say which genres a song or artist belongs to.</summary>
public interface IGenreSource
{
    string Name { get; }
    Task<IReadOnlyList<GenreTag>> GetTagsAsync(TrackInfo track, CancellationToken ct);
}
