using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AutoEqualizer.Core;
using AutoEqualizer.Core.Themes;

namespace AutoEqualizer.Services;

/// <summary>Turns the picture bytes a player sends into a square cover ready to show.</summary>
public static class CoverImage
{
    /// <summary>Null when the bytes aren't a picture Windows can read. The result can be used from any thread.</summary>
    public static ImageSource? Decode(byte[]? bytes) => DecodeWithSeed(bytes).Cover;

    /// <summary>
    /// Decodes the square cover art and extracts a restrained perceptual <see cref="AlbumColorSeed"/> locally
    /// on the caller's thread so Album Glow never touches pixels on the UI thread.
    /// </summary>
    public static (ImageSource? Cover, AlbumColorSeed? Seed) DecodeWithSeed(byte[]? bytes)
    {
        if (bytes is null) return (null, null);
        try
        {
            using var stream = new MemoryStream(bytes);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var pixels = new byte[w * h * 4];
            bgra.CopyPixels(pixels, w * 4, 0);

            var (x, y, size) = CoverCrop.Find(pixels, w, h);
            // Copied out of the original, so a large picture isn't kept in memory for a small square.
            var square = new byte[size * size * 4];
            bgra.CopyPixels(new Int32Rect(x, y, size, size), square, size * 4, 0);
            var seed = AlbumColorSeed.Extract(square, size, size);
            var cover = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, square, size * 4);
            cover.Freeze();
            return (cover, seed);
        }
        catch (Exception)
        {
            return (null, null);
        }
    }
}
