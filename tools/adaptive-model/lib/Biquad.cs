/// <summary>The usual second-order filters from the Audio EQ Cookbook (R. Bristow-Johnson).</summary>
internal struct Biquad
{
    private double _b0, _b1, _b2, _a1, _a2, _s1, _s2;

    private static Biquad Create(double b0, double b1, double b2, double a0, double a1, double a2) =>
        new() { _b0 = b0 / a0, _b1 = b1 / a0, _b2 = b2 / a0, _a1 = a1 / a0, _a2 = a2 / a0 };

    public static Biquad LowPass(double rate, double hz)
    {
        var (cos, alpha) = Angle(rate, hz);
        return Create((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public static Biquad HighPass(double rate, double hz)
    {
        var (cos, alpha) = Angle(rate, hz);
        return Create((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public static Biquad LowShelf(double rate, double hz, double db) => Shelf(rate, hz, db, 1);

    public static Biquad HighShelf(double rate, double hz, double db) => Shelf(rate, hz, db, -1);

    public double Run(double x)
    {
        var y = _b0 * x + _s1;
        _s1 = _b1 * x - _a1 * y + _s2;
        _s2 = _b2 * x - _a2 * y;
        return y;
    }

    // The high shelf is the low shelf with the sign of the cosine turned around.
    private static Biquad Shelf(double rate, double hz, double db, int side)
    {
        var (cos, alpha) = Angle(rate, hz);
        cos *= side;
        var a = Math.Pow(10, db / 40);
        var root = 2 * Math.Sqrt(a) * alpha;
        return Create(
            a * (a + 1 - (a - 1) * cos + root), side * 2 * a * (a - 1 - (a + 1) * cos), a * (a + 1 - (a - 1) * cos - root),
            a + 1 + (a - 1) * cos + root, side * -2 * (a - 1 + (a + 1) * cos), a + 1 + (a - 1) * cos - root);
    }

    private static (double Cos, double Alpha) Angle(double rate, double hz)
    {
        var angle = 2 * Math.PI * Math.Min(hz, rate * 0.45) / rate;
        return (Math.Cos(angle), Math.Sin(angle) / Math.Sqrt(2));
    }
}
