namespace AutoEqualizer.Core;

/// <summary>
/// Finds the album art inside the picture a player hands to Windows. Some players (Spotify among them) send a square
/// with transparent edges and their logo underneath; the art is the opaque square between the edges.
/// </summary>
public static class CoverCrop
{
    /// <summary>The square to show, from 32-bit BGRA pixels. The centred square when the picture has no transparent edges.</summary>
    public static (int X, int Y, int Size) Find(byte[] bgra, int width, int height)
    {
        var side = Math.Min(width, height);
        var centred = ((width - side) / 2, (height - side) / 2, side);
        bool Opaque(int x, int y) => bgra[(y * width + x) * 4 + 3] > 200;

        // Read across at a third of the height and down the middle: always over the art, never over a logo below it.
        int row = height / 3, column = width / 2;
        int left = 0, right = width - 1, top = 0;
        while (left < width && !Opaque(left, row)) left++;
        while (right > left && !Opaque(right, row)) right--;
        while (top < height && !Opaque(column, top)) top++;

        var size = right - left + 1;
        var hasEdges = left > 0 && right < width - 1;
        // Anything that doesn't look like padded art (tiny, or running off the picture) is shown whole.
        return hasEdges && size >= side / 2 && top + size <= height ? (left, top, size) : centred;
    }
}
