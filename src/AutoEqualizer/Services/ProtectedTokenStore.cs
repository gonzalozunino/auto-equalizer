using System.IO;
using System.Security.Cryptography;
using System.Text;
using AutoEqualizer.Core;

namespace AutoEqualizer.Services;

/// <summary>Keeps the Spotify refresh token encrypted so only this Windows user can read it.</summary>
public sealed class ProtectedTokenStore : ITokenStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoEqualizer", "spotify.token");

    public string? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Save(string? refreshToken)
    {
        try
        {
            if (string.IsNullOrEmpty(refreshToken))
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(refreshToken), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(FilePath, data);
        }
        catch (Exception)
        {
            // If it can't be saved the user just connects again next time.
        }
    }
}
