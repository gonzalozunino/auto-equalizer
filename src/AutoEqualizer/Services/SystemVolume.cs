using System.Runtime.InteropServices;

namespace AutoEqualizer.Services;

/// <summary>Reads the Windows volume of the speakers or headphones in use.</summary>
internal static class SystemVolume
{
    /// <summary>From 0 to 1, or null if there is no output device or Windows won't say.</summary>
    public static double? Read()
    {
        object? enumerator = null, device = null, endpoint = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            // Asked for every time, so plugging in headphones or a Bluetooth speaker just works.
            if (((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(RenderFlow, MultimediaRole, out var d) != 0) return null;
            device = d;
            var id = typeof(IAudioEndpointVolume).GUID;
            if (d.Activate(ref id, ClsCtxAll, IntPtr.Zero, out endpoint) != 0) return null;
            return ((IAudioEndpointVolume)endpoint).GetMasterVolumeLevelScalar(out var level) == 0 ? level : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            foreach (var com in new[] { endpoint, device, enumerator })
                if (com is not null) Marshal.ReleaseComObject(com);
        }
    }

    private const int RenderFlow = 0;
    private const int MultimediaRole = 1;
    private const int ClsCtxAll = 23;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    // Only the methods up to the one we call are declared; their order must match Windows' own interfaces.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    }
}
