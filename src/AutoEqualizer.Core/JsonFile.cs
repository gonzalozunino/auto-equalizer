using System.Text.Json;

namespace AutoEqualizer.Core;

/// <summary>Small JSON files the app keeps for the user. Unreadable files load as null; saves never leave half a file.</summary>
internal static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static T? Load<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Save<T>(string path, T value, bool indented = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, indented ? Options : null));
        File.Move(tmp, path, overwrite: true);
    }
}
