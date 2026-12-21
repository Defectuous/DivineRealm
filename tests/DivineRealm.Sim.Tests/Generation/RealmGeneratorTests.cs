using DivineRealm.Data;
using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

namespace DivineRealm.Sim.Tests.Generation;

public class RealmGeneratorTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();
    private static readonly DateTimeOffset Created = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SameSeedGivesIdenticalRealm()
    {
        string a = RealmSerializer.ToJson(RealmGenerator.Generate(Data, 77, "A", Created));
        string b = RealmSerializer.ToJson(RealmGenerator.Generate(Data, 77, "A", Created));
        Assert.Equal(a, b);
    }

    [Fact]
    public void RealmRespectsBalanceRanges()
    {
        BalanceDef bal = Data.Balance;
        for (ulong seed = 1; seed <= 50; seed++)
        {
            Realm realm = RealmGenerator.Generate(Data, seed, "R", Created);

            Assert.InRange(realm.Regions.Count, bal.RegionCountMin, bal.RegionCountMax);
            Assert.InRange(realm.AreaKm2, bal.RealmAreaMinKm2 - 10, bal.RealmAreaMaxKm2 + 10); // rounding slack
            Assert.Single(realm.Settlements);
            Assert.InRange(realm.Settlements[0].Population, bal.StartingPopulationMin, bal.StartingPopulationMax);
            Assert.Equal(Biome.Grassland, realm.Regions[0].Biome);
            Assert.Equal(bal.StartingCoins, realm.Coins);
        }
    }

    [Fact]
    public void RegionGraphIsConnectedAndSymmetric()
    {
        for (ulong seed = 1; seed <= 50; seed++)
        {
            Realm realm = RealmGenerator.Generate(Data, seed, "R", Created);

            // Every border goes both ways.
            foreach (Region r in realm.Regions)
                foreach (string n in r.NeighborIds)
                    Assert.Contains(r.Id, realm.FindRegion(n)!.NeighborIds);

            // Every region is reachable from the first one (radius = region count covers everything).
            var reachable = ModifierCalculator.RegionsWithin(realm, realm.Regions[0].Id, realm.Regions.Count);
            Assert.Equal(realm.Regions.Count, reachable.Count);
        }
    }

    [Fact]
    public void EveryBiomeAppearsAndNoneDominates()
    {
        // Biomes come from each realm's climate, steered by generationWeight, so across many
        // realms every biome should show up, and no single one should take over.
        var counts = new Dictionary<Biome, int>();
        int total = 0;
        for (ulong seed = 1; seed <= 300; seed++)
            foreach (Region r in RealmGenerator.Generate(Data, seed, "R", Created).Regions.Skip(1))
            {
                counts[r.Biome] = counts.GetValueOrDefault(r.Biome) + 1;
                total++;
            }

        foreach (Biome biome in Enum.GetValues<Biome>())
            Assert.InRange((double)counts.GetValueOrDefault(biome) / total, 0.03, 0.4);
    }
    [Fact]
    public void WeightedIndexFollowsWeights()
    {
        var rng = new Pcg32(5);
        double[] weights = [3, 3, 2, 1, 1, 1, 2];
        int[] counts = new int[weights.Length];
        const int draws = 130_000;
        for (int i = 0; i < draws; i++)
            counts[RealmGenerator.WeightedIndex(rng, weights)]++;

        // Each index should get its weight's share of 13 (±10%).
        for (int i = 0; i < weights.Length; i++)
        {
            double expected = draws * weights[i] / 13;
            Assert.InRange(counts[i], expected * 0.9, expected * 1.1);
        }
    }

    [Fact]
    public void SpeciesOnlyLiveInTheirBiomes()
    {
        Realm realm = RealmGenerator.Generate(Data, 3, "R", Created);
        foreach (SpeciesPopulation pop in realm.Species)
        {
            Biome biome = realm.FindRegion(pop.RegionId)!.Biome;
            Assert.Contains(biome, Data.SpeciesById[pop.SpeciesId].Biomes);
        }
    }
}
