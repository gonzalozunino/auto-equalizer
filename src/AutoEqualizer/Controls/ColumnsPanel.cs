using System.Windows;
using System.Windows.Controls;

namespace AutoEqualizer.Controls;

/// <summary>Stacks its children, in two columns when there's room. The first column is read first.</summary>
public sealed class ColumnsPanel : Panel
{
    /// <summary>The width from which there are two columns.</summary>
    public double WideWidth { get; set; } = 1100;

    public double Gap { get; set; } = 24;

    // The first child of the second column. A section that opens or closes must not send others to the other column.
    private int _split;
    private double _splitWidth;
    private List<UIElement> _splitChildren = [];

    protected override Size MeasureOverride(Size available)
    {
        var bounded = !double.IsInfinity(available.Width);
        var wide = bounded && available.Width >= WideWidth;
        var column = wide ? (available.Width - Gap) / 2 : available.Width;
        foreach (UIElement child in InternalChildren) child.Measure(new Size(column, double.PositiveInfinity));

        var shown = Shown();
        if (!wide) _split = shown.Count;
        else if (_splitWidth != column || !shown.SequenceEqual(_splitChildren)) _split = Balance(shown);
        (_splitWidth, _splitChildren) = (wide ? column : 0, shown);
        return new Size(bounded ? available.Width : shown.Select(c => c.DesiredSize.Width).DefaultIfEmpty().Max(),
            Math.Max(TotalHeight(shown.Take(_split)), TotalHeight(shown.Skip(_split))));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var shown = Shown();
        var column = _splitWidth > 0 ? (final.Width - Gap) / 2 : final.Width;
        double y = 0;
        for (var i = 0; i < shown.Count; i++)
        {
            if (i == _split) y = 0;
            shown[i].Arrange(new Rect(i < _split ? 0 : column + Gap, y, column, shown[i].DesiredSize.Height));
            y += shown[i].DesiredSize.Height;
        }
        return final;
    }

    private List<UIElement> Shown() => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();

    private static double TotalHeight(IEnumerable<UIElement> children) => children.Sum(c => c.DesiredSize.Height);

    /// <summary>The split that makes the taller column as short as possible. A single child stays in the first one.</summary>
    private static int Balance(List<UIElement> shown) => Enumerable.Range(1, Math.Max(1, shown.Count))
        .MinBy(split => Math.Max(TotalHeight(shown.Take(split)), TotalHeight(shown.Skip(split))));
}
