using System.Diagnostics;
using System.Windows.Interop;

namespace AutoEqualizer.Services;

/// <summary>
/// System-wide keyboard shortcuts backed by a hidden Win32 message-only window so they work
/// even when the main window is closed to the tray, started minimized, or in Overlay mode.
/// </summary>
internal sealed class GlobalHotkeys : IDisposable
{
    private static readonly IntPtr HWND_MESSAGE = new(-3);
    private const int BypassId = 1;
    private const int VoiceId = 2;
    private const uint VkF9 = 0x78;
    private const uint VkF10 = 0x79;
    private const uint Modifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT;

    private HwndSource? _source;
    private bool _bypassRegistered;
    private bool _voiceRegistered;
    private bool _disposed;

    public event EventHandler? BypassPressed;
    public event EventHandler? VoicePressed;

    /// <summary>
    /// Registers or unregisters global shortcuts independently. Returns a warning if another app already claimed
    /// one or both enabled shortcuts, or null when everything succeeded (or shortcuts are off).
    /// </summary>
    public string? SetEnabled(bool bypassEnabled, bool voiceEnabled)
    {
        if (_disposed) return null;
        if (!bypassEnabled && !voiceEnabled)
        {
            UnregisterAll();
            return null;
        }

        try
        {
            var hwnd = EnsureHandle();
            if (hwnd == IntPtr.Zero) return "Couldn't register global shortcuts.";

            if (bypassEnabled)
            {
                if (!_bypassRegistered)
                    _bypassRegistered = NativeMethods.RegisterHotKey(hwnd, BypassId, Modifiers, VkF9);
            }
            else if (_bypassRegistered)
            {
                NativeMethods.UnregisterHotKey(hwnd, BypassId);
                _bypassRegistered = false;
            }

            if (voiceEnabled)
            {
                if (!_voiceRegistered)
                    _voiceRegistered = NativeMethods.RegisterHotKey(hwnd, VoiceId, Modifiers, VkF10);
            }
            else if (_voiceRegistered)
            {
                NativeMethods.UnregisterHotKey(hwnd, VoiceId);
                _voiceRegistered = false;
            }

            var bypassFailed = bypassEnabled && !_bypassRegistered;
            var voiceFailed = voiceEnabled && !_voiceRegistered;
            return (bypassFailed, voiceFailed) switch
            {
                (false, false) => null,
                (true, true) => "Ctrl+Shift+F9 and Ctrl+Shift+F10 are already used by another app.",
                (true, false) => "Ctrl+Shift+F9 is already used by another app.",
                (false, true) => "Ctrl+Shift+F10 is already used by another app.",
            };
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return "Couldn't register global shortcuts.";
        }
    }

    private IntPtr EnsureHandle()
    {
        if (_source is not null) return _source.Handle;
        var parameters = new HwndSourceParameters("AutoEqualizerHotkeys")
        {
            ParentWindow = HWND_MESSAGE,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        return _source.Handle;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            switch (wParam.ToInt32())
            {
                case BypassId:
                    handled = true;
                    BypassPressed?.Invoke(this, EventArgs.Empty);
                    break;
                case VoiceId:
                    handled = true;
                    VoicePressed?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        return IntPtr.Zero;
    }

    private void UnregisterAll()
    {
        if (_source is null || _source.Handle == IntPtr.Zero) return;
        var hwnd = _source.Handle;
        try
        {
            if (_bypassRegistered)
            {
                NativeMethods.UnregisterHotKey(hwnd, BypassId);
                _bypassRegistered = false;
            }
            if (_voiceRegistered)
            {
                NativeMethods.UnregisterHotKey(hwnd, VoiceId);
                _voiceRegistered = false;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }
    }
}
