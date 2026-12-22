namespace Realmforge.Sim.Random;

/// <summary>
/// Our own random number generator (PCG32), used instead of System.Random so the same
/// seed gives the same realm on every machine and every .NET version. Its whole state is
/// one number, saved with the realm, so a reloaded realm carries on the same sequence.
///
/// C# vs Python: like random.Random(seed), but we control the algorithm.
/// </summary>
public sealed class Pcg32
{
    private const ulong Multiplier = 6364136223846793005UL;
    private const ulong Increment = 1442695040888963407UL; // must be odd

    /// <summary>The generator's state. Saved with the realm (public so JSON can store it).</summary>
    public ulong State { get; set; }

    public Pcg32() { }

    public Pcg32(ulong seed)
    {
        State = 0;
        NextUInt();
        State += seed;
        NextUInt();
    }

    public uint NextUInt()
    {
        ulong old = State;
        State = unchecked(old * Multiplier + Increment);
        uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
        int rotate = (int)(old >> 59);
        return (xorShifted >> rotate) | (xorShifted << (-rotate & 31));
    }

    /// <summary>A whole number from 0 up to, but not including, <paramref name="max"/>.</summary>
    public int Next(int max) => max <= 0 ? 0 : (int)(NextUInt() % (uint)max);

    /// <summary>A whole number from <paramref name="min"/> up to, but not including, <paramref name="max"/>.</summary>
    public int Next(int min, int max) => min + Next(max - min);

    /// <summary>A fraction from 0.0 up to, but not including, 1.0.</summary>
    public double NextDouble() => NextUInt() / 4294967296.0;

    /// <summary>True with probability <paramref name="p"/> (0 to 1).</summary>
    public bool Chance(double p) => NextDouble() < p;
}
