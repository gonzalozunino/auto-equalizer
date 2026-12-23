/// <summary>SplitMix64. Written out so that a seed gives the same sources on every .NET version.</summary>
internal sealed class Rng(ulong seed)
{
    private ulong _state = seed;

    public ulong Next()
    {
        var z = _state += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    /// <summary>From 0 up to but not including 1.</summary>
    public double Unit() => (Next() >> 11) * (1.0 / (1UL << 53));

    public double Range(double min, double max) => min + (max - min) * Unit();

    public int Int(int min, int maxExclusive) => min + (int)(Unit() * (maxExclusive - min));

    public bool Chance(double probability) => Unit() < probability;

    /// <summary>A generator of its own, so that how much one part draws never changes another.</summary>
    public Rng Fork() => new(Next());
}
