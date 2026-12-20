namespace DivineRealm.Sim.Core;

/// <summary>
/// PCG32 pseudo-random number generator (Melissa O'Neill, pcg-random.org).
///
/// Why not System.Random? Its algorithm is an implementation detail that has
/// changed between .NET versions. PCG32 is a few lines of integer math, so the
/// same seed gives the same numbers on every OS, CPU and .NET version. The server,
/// the CLI and the Godot client then all agree.
///
/// Every source of randomness in the simulation must come from one of these.
/// </summary>
public sealed class Pcg32
{
    // The LCG multiplier from the reference implementation.
    private const ulong Multiplier = 6364136223846793005UL;

    // C# vs Python: `ulong` is a fixed-size 64-bit unsigned integer. Python ints
    // never overflow, but a ulong wraps around modulo 2^64. PCG relies on that
    // wraparound. The `unchecked` blocks below say explicitly that wrapping is
    // intended, so the math stays correct even if overflow checking is turned on.
    private ulong _state;
    private readonly ulong _increment; // must be odd; selects one of 2^63 streams

    /// <summary>
    /// Creates a generator. <paramref name="seed"/> picks the starting point.
    /// <paramref name="stream"/> picks an independent sequence, so one seed can
    /// give several generators that don't overlap, e.g. one per realm system.
    /// </summary>
    // C# vs Python: `ulong stream = 54` is a default argument, like `stream=54` in a def.
    public Pcg32(ulong seed, ulong stream = 54)
    {
        // Seeding procedure from pcg32_srandom_r in the reference C code.
        _state = 0;
        _increment = (stream << 1) | 1UL;
        NextUInt();
        unchecked { _state += seed; }
        NextUInt();
    }

    // Private constructor used when restoring a saved generator.
    private Pcg32(ulong state, ulong increment, bool _)
    {
        _state = state;
        _increment = increment;
    }

    /// <summary>Returns the next 32 random bits (0 .. 4,294,967,295).</summary>
    public uint NextUInt()
    {
        unchecked
        {
            ulong old = _state;
            _state = old * Multiplier + _increment;

            // Output function: xorshift the high bits, then rotate by a random amount.
            uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
            int rotation = (int)(old >> 59);
            return (xorShifted >> rotation) | (xorShifted << (-rotation & 31));
        }
    }

    /// <summary>
    /// Returns an integer in [0, maxExclusive) with no modulo bias. This is
    /// Python's <c>random.randrange(maxExclusive)</c>.
    /// </summary>
    public int NextInt(int maxExclusive)
    {
        if (maxExclusive <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), "Must be greater than 0.");

        uint bound = (uint)maxExclusive;

        // A plain `NextUInt() % bound` slightly favours small numbers. Drawing
        // again whenever the value falls in the uneven leftover range at the
        // bottom removes that bias. In practice this almost never loops.
        uint threshold = unchecked(0u - bound) % bound;
        while (true)
        {
            uint r = NextUInt();
            if (r >= threshold)
                return (int)(r % bound);
        }
    }

    /// <summary>
    /// Returns an integer in [minInclusive, maxExclusive), like Python's
    /// <c>random.randrange(min, max)</c>.
    /// </summary>
    public int NextInt(int minInclusive, int maxExclusive)
    {
        // C# vs Python: two methods can share a name if their parameters differ
        // ("overloading"). Python would use one def with an optional argument.
        if (maxExclusive <= minInclusive)
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), "Must be greater than minInclusive.");

        long range = (long)maxExclusive - minInclusive; // long avoids overflow for huge spans
        if (range > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), "Range too large.");

        return minInclusive + NextInt((int)range);
    }

    /// <summary>
    /// Returns a double in [0.0, 1.0), like Python's <c>random.random()</c>.
    /// Built from 53 random bits, the full precision of a double, so the result
    /// is exact and identical on every platform.
    /// </summary>
    public double NextDouble()
    {
        ulong bits = ((ulong)NextUInt() << 32) | NextUInt();
        return (bits >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>Returns true with the given probability (0..1). Used for random events.</summary>
    public bool Chance(double probability) => NextDouble() < probability;
    // C# vs Python: `=> expr` is shorthand for a method body of `{ return expr; }`.

    /// <summary>
    /// Captures the generator's exact position, so a saved realm continues with
    /// the same random numbers after loading.
    /// </summary>
    public Pcg32State GetState() => new(_state, _increment);

    /// <summary>Recreates a generator at exactly the position captured by <see cref="GetState"/>.</summary>
    public static Pcg32 FromState(Pcg32State saved)
    {
        if ((saved.Increment & 1UL) == 0)
            throw new ArgumentException("Increment must be odd; state is corrupt.", nameof(saved));
        return new Pcg32(saved.State, saved.Increment, true);
    }
}

/// <summary>
/// A snapshot of a <see cref="Pcg32"/>, small enough to store in a save file.
/// </summary>
// C# vs Python: a `record struct` is like a frozen @dataclass. It's a value with
// generated equality and ToString(). `(ulong State, ulong Increment)` declares the
// fields and the constructor in one line.
public readonly record struct Pcg32State(ulong State, ulong Increment);
