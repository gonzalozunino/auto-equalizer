namespace AutoEqualizer.Core.Themes;

/// <summary>Keeps the overlay's text readable at any opacity, over any window.</summary>
public static class OverlayText
{
    /// <summary>How solid the surface behind the text has to be: every theme's text then passes 4.5:1 over black and over white.</summary>
    public const double SolidBehindText = 0.94;

    /// <summary>The opacity of the strips behind the text, drawn on a panel that has <paramref name="panelOpacity"/>.</summary>
    public static double Backing(double panelOpacity) =>
        panelOpacity >= SolidBehindText ? 0 : 1 - (1 - SolidBehindText) / (1 - panelOpacity);
}
