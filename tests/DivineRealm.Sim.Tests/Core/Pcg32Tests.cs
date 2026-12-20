using DivineRealm.Sim.Core;

namespace DivineRealm.Sim.Tests.Core;

// C# vs Python (pytest): a public class holds the tests. [Fact] marks a test with
// no parameters, like a plain `def test_...()`. [Theory] + [InlineData] is
// pytest's @pytest.mark.parametrize.
public class Pcg32Tests
{
    [Fact]
    public void MatchesReferenceImplementation()
    {
        // These are the first outputs of the official pcg32 demo (pcg-c-basic)
        // for seed 42, stream 54. Matching them proves the algorithm is exact.
        var rng = new Pcg32(seed: 42, stream: 54);
        uint[] expected = [0xa15c02b7, 0x7b47f409, 0xba1d3330, 0x83d2f293, 0xbfa4784b, 0xcbed606e];

        foreach (uint value in expected)
            Assert.Equal(value, rng.NextUInt());
    }

    [Fact]
    public void SameSeedGivesSameSequence()
    {
        var a = new Pcg32(12345);
        var b = new Pcg32(12345);

        for (int i = 0; i < 1000; i++)
            Assert.Equal(a.NextUInt(), b.NextUInt());
    }

    [Fact]
    public void DifferentSeedsGiveDifferentSequences()
    {
        var a = new Pcg32(1);
        var b = new Pcg32(2);

        // C# vs Python: Enumerable.Range(0, 10).Select(...) is LINQ, roughly
        // `[f(i) for i in range(10)]`. ToArray() makes it a concrete array.
        uint[] seqA = Enumerable.Range(0, 10).Select(_ => a.NextUInt()).ToArray();
        uint[] seqB = Enumerable.Range(0, 10).Select(_ => b.NextUInt()).ToArray();

        Assert.NotEqual(seqA, seqB);
    }

    [Fact]
    public void DifferentStreamsGiveDifferentSequences()
    {
        var a = new Pcg32(seed: 7, stream: 1);
        var b = new Pcg32(seed: 7, stream: 2);

        uint[] seqA = Enumerable.Range(0, 10).Select(_ => a.NextUInt()).ToArray();
        uint[] seqB = Enumerable.Range(0, 10).Select(_ => b.NextUInt()).ToArray();

        Assert.NotEqual(seqA, seqB);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(1000)]
    [InlineData(int.MaxValue)]
    public void NextIntStaysInRange(int max)
    {
        var rng = new Pcg32(99);
        for (int i = 0; i < 10_000; i++)
        {
            int value = rng.NextInt(max);
            Assert.InRange(value, 0, max - 1);
        }
    }

    [Fact]
    public void NextIntWithMinStaysInRange()
    {
        var rng = new Pcg32(99);
        for (int i = 0; i < 10_000; i++)
            Assert.InRange(rng.NextInt(-5, 5), -5, 4);
    }

    [Fact]
    public void NextIntIsRoughlyUniform()
    {
        // Roll a 6-sided die 60,000 times; each face should come up about 10,000 times.
        // The seed is fixed, so this test gives the same result every run.
        var rng = new Pcg32(2024);
        int[] counts = new int[6];
        for (int i = 0; i < 60_000; i++)
            counts[rng.NextInt(6)]++;

        foreach (int count in counts)
            Assert.InRange(count, 9_500, 10_500);
    }

    [Fact]
    public void NextDoubleIsInUnitInterval()
    {
        var rng = new Pcg32(5);
        double sum = 0;
        for (int i = 0; i < 100_000; i++)
        {
            double d = rng.NextDouble();
            Assert.True(d >= 0.0 && d < 1.0, $"Out of range: {d}");
            sum += d;
        }

        // The average of uniform [0,1) values should be close to 0.5.
        Assert.InRange(sum / 100_000, 0.49, 0.51);
    }

    [Fact]
    public void ChanceRespectsProbability()
    {
        var rng = new Pcg32(8);
        Assert.False(rng.Chance(0.0));
        Assert.True(rng.Chance(1.0));

        int hits = Enumerable.Range(0, 100_000).Count(_ => rng.Chance(0.25));
        Assert.InRange(hits, 24_000, 26_000);
    }

    [Fact]
    public void SavedStateResumesExactSequence()
    {
        var original = new Pcg32(777);
        for (int i = 0; i < 50; i++) original.NextUInt(); // advance partway

        Pcg32State saved = original.GetState();
        var restored = Pcg32.FromState(saved);

        for (int i = 0; i < 1000; i++)
            Assert.Equal(original.NextUInt(), restored.NextUInt());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void NextIntRejectsNonPositiveMax(int max)
    {
        var rng = new Pcg32(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.NextInt(max));
    }

    [Fact]
    public void FromStateRejectsEvenIncrement()
    {
        Assert.Throws<ArgumentException>(() => Pcg32.FromState(new Pcg32State(123, 2)));
    }
}
