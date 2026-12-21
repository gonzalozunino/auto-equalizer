namespace AutoEqualizer.Core;

/// <summary>The song currently playing, as reported by Windows.</summary>
public sealed record TrackInfo(string Title, string Artist, string Album = "")
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Artist);

    /// <summary>The first credited artist ("Daft Punk, Pharrell Williams" becomes "Daft Punk").</summary>
    public string PrimaryArtist
    {
        get
        {
            var a = Artist;
            foreach (var sep in new[] { ", ", "; ", " feat. ", " feat ", " ft. ", " featuring " })
            {
                var i = a.IndexOf(sep, StringComparison.OrdinalIgnoreCase);
                if (i > 0) a = a[..i];
            }
            return a.Trim();
        }
    }

    public string CacheKey => $"{PrimaryArtist}|{Title}".ToLowerInvariant();
}
