namespace AutoEqualizer.Core;

/// <summary>
/// Replaces a file without ever leaving it empty or half written: the new text goes to a temp file next to it,
/// which is then swapped in. If the swap keeps failing (another program, such as Equalizer APO, has the file
/// open), the old file stays exactly as it was and the caller can try again later.
/// </summary>
public static class SafeFileWriter
{
    public const int DefaultAttempts = 6;

    /// <param name="replace">Moves the first path over the second. Tests pass a fake; the app passes File.Move.</param>
    /// <param name="sleep">Waits between attempts, in milliseconds.</param>
    /// <returns>Null when written, otherwise the last error.</returns>
    public static Exception? Write(string path, string text, Action<string, string>? replace = null,
        Action<int>? sleep = null, int attempts = DefaultAttempts)
    {
        replace ??= (from, to) => File.Move(from, to, overwrite: true);
        sleep ??= Thread.Sleep;
        var tmp = path + ".tmp";
        Exception? last = null;
        try
        {
            File.WriteAllText(tmp, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(tmp);
            return ex;
        }

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                replace(tmp, path);
                return null;
            }
            // While another process has the file open, Windows reports the clash as IOException or as
            // UnauthorizedAccessException ("access denied").
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                if (attempt < attempts - 1) sleep(15 + attempt * 15);
            }
        }
        TryDelete(tmp);
        return last;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // A leftover temp file is harmless: Equalizer APO only reads the files config.txt includes.
        }
    }
}
