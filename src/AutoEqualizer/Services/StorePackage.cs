using System.Runtime.InteropServices;

namespace AutoEqualizer.Services;

/// <summary>Tells the Microsoft Store (MSIX) build apart from the GitHub one, which installs Equalizer APO itself.</summary>
internal static class StorePackage
{
    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);

    /// <summary>True when running from an MSIX package (the Store build).</summary>
    public static bool IsPackaged { get; } = DetectPackaged();

    /// <summary>True when Windows launched the app at sign-in through the package's startup task.</summary>
    public static bool LaunchedAtStartup()
    {
        if (!IsPackaged) return false;
        try
        {
            var args = Windows.ApplicationModel.AppInstance.GetActivatedEventArgs();
            return args?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool DetectPackaged()
    {
        try
        {
            var length = 0;
            return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
        }
        catch (Exception)
        {
            return false; // Older Windows without the API is never packaged.
        }
    }
}
