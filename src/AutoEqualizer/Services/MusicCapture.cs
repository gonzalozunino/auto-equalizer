using System.Diagnostics;
using System.Runtime.InteropServices;
using AutoEqualizer.Core.Listening;

namespace AutoEqualizer.Services;

/// <summary>
/// Hears what one app plays, through Windows' process loopback (Windows 10 2004 and later): before the equalizer, the
/// speakers' own effects and the Windows volume. It never opens a microphone. Everything runs on its own thread.
/// </summary>
internal sealed unsafe class MusicCapture : IDisposable
{
    public delegate void Samples(ReadOnlySpan<float> stereo);

    private const uint Silent = 2; // AUDCLNT_BUFFERFLAGS_SILENT
    private readonly string _player;
    private readonly Samples _heard;
    private readonly Action _failed;
    private volatile bool _stop;

    /// <param name="heard">Called on the capture thread with interleaved stereo at <see cref="SongListener.Rate"/>, and
    /// with nothing a few times a second while the app is quiet.</param>
    public MusicCapture(string player, Samples heard, Action failed)
    {
        (_player, _heard, _failed) = (player, heard, failed);
        new Thread(Run) { IsBackground = true, Name = "Music capture" }.Start();
    }

    /// <summary>Doesn't wait for the thread, which stops within 0.2 seconds.</summary>
    public void Dispose() => _stop = true;

    private void Run()
    {
        try { Listen(); }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (!_stop) _failed();
        }
    }

    private void Listen()
    {
        using var ready = new AutoResetEvent(false);
        var client = Open(FindProcess(_player));
        IAudioCaptureClient? reader = null;
        try
        {
            var format = new Format { Tag = 3, Channels = 2, Rate = SongListener.Rate, Bytes = SongListener.Rate * 8, Align = 8, Bits = 32 };
            // Loopback, event driven, converted by Windows to this format.
            Check(client.Initialize(0, 0x20000 | 0x40000 | 0x80000000 | 0x08000000, 200000, 0, (nint)(&format), 0));
            Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
            var service = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(in service, out var found));
            reader = (IAudioCaptureClient)found;
            Check(client.Start());
            while (!_stop)
            {
                ready.WaitOne(200);
                while (!_stop)
                {
                    Check(reader.GetNextPacketSize(out var next));
                    if (next == 0) break;
                    Check(reader.GetBuffer(out var data, out var frames, out var flags, out _, out _));
                    try
                    {
                        if ((flags & Silent) == 0) _heard(new ReadOnlySpan<float>((void*)data, checked((int)frames * 2)));
                    }
                    finally { Check(reader.ReleaseBuffer(frames)); }
                }
                if (!_stop) _heard([]);
            }
            client.Stop();
        }
        finally
        {
            if (reader != null) Marshal.ReleaseComObject(reader);
            Marshal.ReleaseComObject(client);
        }
    }

    /// <summary>The app's first process: the rest, such as the one that plays Spotify's sound, are its children.</summary>
    private static uint FindProcess(string player)
    {
        using var self = Process.GetCurrentProcess();
        Process? first = null;
        var start = DateTime.MaxValue;
        foreach (var process in Process.GetProcessesByName(ProcessName(player)))
        {
            try
            {
                if (process.SessionId == self.SessionId && process.StartTime < start) (first, start) = (process, process.StartTime);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // It closed, or belongs to another user.
            }
        }
        return first is null ? throw new InvalidOperationException($"No process for {player}.") : (uint)first.Id;
    }

    /// <summary>Windows' media controls name some apps differently from their process.</summary>
    internal static string ProcessName(string player) => player switch
    {
        "Microsoft.ZuneMusic" => "Microsoft.Media.Player",
        "308046B0AF4A39CB" => "firefox",
        _ => player,
    };

    private static IAudioClient Open(uint process)
    {
        var target = stackalloc uint[3] { 1, process, 0 }; // Process loopback, of this process and its children.
        var options = new PropVariant { Type = 65, Size = 12, Data = (nint)target };
        var iid = typeof(IAudioClient).GUID;
        var done = new Completion();
        Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", in iid, in options, done, out var operation));
        if (!done.Signal.WaitOne(5000)) throw new TimeoutException("Windows didn't answer.");
        operation.GetActivateResult(out var result, out var client);
        Check(result);
        return (IAudioClient)client;
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, in Guid iid,
        in PropVariant options, ICompletion done, out IOperation operation);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public uint Size;
        [FieldOffset(16)] public nint Data;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct Format
    {
        public ushort Tag, Channels;
        public uint Rate, Bytes;
        public ushort Align, Bits, Extra;
    }

    private sealed class Completion : ICompletion, IAgile
    {
        public readonly ManualResetEvent Signal = new(false);
        public void ActivateCompleted(IOperation operation) => Signal.Set();
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgile;

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompletion { void ActivateCompleted(IOperation operation); }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOperation { void GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client); }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int share, uint flags, long buffer, long period, nint format, nint session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int share, nint format, out nint closest);
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
