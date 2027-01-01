using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AutoEqualizer;

/// <summary>In a small window, "All presets" makes the window taller instead of scrolling.</summary>
public partial class MainWindow
{
    private double _catalogGrowth;
    private (double Before, double After)? _catalogTop;

    /// <summary>The height the window gained for the presets. A maximized window gains none.</summary>
    private double CatalogGrowth => WindowState == WindowState.Maximized ? 0 : _catalogGrowth;

    /// <summary>
    /// Gives the whole gain to the presets, so the song and the EQ keep their size and place in the window.
    /// The window grows down; it only moves up by what doesn't fit on the screen. The rest, if any, still scrolls.
    /// </summary>
    private void FitWindowToCatalog()
    {
        if (!IsLoaded || WindowState != WindowState.Normal || _state.LoungeMode || _studioBounds != null) return;
        bool open = PresetCatalog.Visibility == Visibility.Visible;
        if (open && (_isWide == true || !BrowsePanel.IsVisible)) return;

        var area = ScreenArea();
        double growth = 0;
        if (open)
        {
            UpdateLayout();
            double missing = (BrowsePanel.ExtentHeight - BrowsePanel.ViewportHeight) * _scale;
            growth = Math.Clamp(Math.Ceiling(_catalogGrowth + missing), 0, Math.Max(0, area.Height - (ActualHeight - _catalogGrowth)));
        }
        double change = growth - _catalogGrowth;
        if (Math.Abs(change) < 1) return;

        double height = Math.Max(MinHeight, ActualHeight + change), top = Top;
        if (!open)
        {
            if (_catalogTop is { } moved && Math.Abs(Top - moved.After) < 1) top = moved.Before;
            _catalogTop = null;
        }
        else if (change > 0 && Top + height > area.Bottom)
        {
            top = Math.Min(Top, Math.Max(area.Top, area.Bottom - height));
            _catalogTop = (_catalogTop?.Before ?? Top, top);
        }
        _catalogGrowth = growth;
        if (top != Top) Top = top;
        Height = height;
    }

    /// <summary>The free area of the screen the window is on, without the taskbar.</summary>
    private Rect ScreenArea()
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target ||
            !GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(this).Handle, 2), ref info))
            return SystemParameters.WorkArea;
        Matrix toUnits = target.TransformFromDevice;
        return new Rect(toUnits.Transform(new Point(info.WorkLeft, info.WorkTop)), toUnits.Transform(new Point(info.WorkRight, info.WorkBottom)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public int Left, Top, Right, Bottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
