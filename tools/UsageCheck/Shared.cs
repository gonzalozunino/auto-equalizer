using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UsageCheck;

/// <summary>Results, screenshots and the Equalizer APO file, which is what the user would hear.</summary>
static class Report
{
    public static string Out = "";
    public static string Apo = "";
    public static int Failed;

    public static bool Check(string what, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? $" [{detail}]" : "")}");
        if (!ok) Failed++;
        return ok;
    }

    public static void Info(string text) => Console.WriteLine("INFO " + text);

    public static string ApoText()
    {
        for (var i = 0; ; i++)
            try { return File.ReadAllText(Path.Combine(Apo, "AutoEqualizer.txt")); }
            catch (IOException) when (i < 20) { Thread.Sleep(25); }
    }

    public static double[] ApoGains() => ApoText().Split('\n').Single(l => l.StartsWith("GraphicEQ:"))[10..].Split(';')
        .Select(p => double.Parse(p.Trim().Split(' ')[1], CultureInfo.InvariantCulture)).ToArray();

    public static string Text(IEnumerable<double> gains) => string.Join(" ", gains.Select(g => g.ToString("0.0", CultureInfo.InvariantCulture)));

    public static bool Close(IEnumerable<double> a, IEnumerable<double> b) => a.Zip(b).All(p => Math.Abs(p.First - p.Second) < 0.11);

    public static void Shot(string name, params nint[] windows)
    {
        int left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0;
        foreach (var window in windows)
        {
            DwmGetWindowAttribute(window, 9 /* extended frame */, out var r, Marshal.SizeOf<RECT>());
            (left, top, right, bottom) = (Math.Min(left, r.Left), Math.Min(top, r.Top), Math.Max(right, r.Right), Math.Max(bottom, r.Bottom));
        }
        (left, top) = (Math.Max(left, 0), Math.Max(top, 0));
        int width = right - left, height = bottom - top;
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height);
        SelectObject(memory, bitmap);
        BitBlt(memory, 0, 0, width, height, screen, left, top, 0x40CC0020);
        var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0)));
        using (var file = File.Create(Path.Combine(Out, name + ".png"))) encoder.Save(file);
        DeleteDC(memory);
        DeleteObject(bitmap);
        ReleaseDC(0, screen);
        Console.WriteLine($"SHOT {name} {width}x{height}");
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out RECT value, int size);
    [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] private static extern nint GetDC(nint window);
    [DllImport("user32")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32")] private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint operation);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
}
