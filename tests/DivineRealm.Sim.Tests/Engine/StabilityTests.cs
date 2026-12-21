using DivineRealm.Data;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Tests.Engine;

/// <summary>
/// Long-run checks that the economy and ecosystem don't explode or collapse.
/// These catch balance regressions when the JSON numbers are changed.
/// </summary>
public class StabilityTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();

    // [Theory] + [InlineData] runs the test once per seed, like @pytest.mark.parametrize.
    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    [InlineData(4UL)]
    [InlineData(5UL)]
    public void EcosystemStaysHealthyFor300Years(ulong seed)
    {
        Realm realm = RealmGenerator.Generate(Data, seed, "Eco", DateTimeOffset.UnixEpoch);
        Dictionary<string, double> start = TotalsBySpecies(realm);

        for (int year = 0; year < 300; year++)
        {
            TickEngine.Advance(realm, Data, Realm.TicksPerYear);

            foreach (Region r in realm.Regions)
            {
                double capacity = Data.Biome(r.Biome).VegetationPerKm2 * r.AreaKm2;
                Assert.InRange(r.Vegetation, 0, capacity * 1.5); // buildings can raise capacity a bit
            }
            Assert.All(realm.Species, p => Assert.True(double.IsFinite(p.Count) && p.Count >= 0));
        }

        Dictionary<string, double> end = TotalsBySpecies(realm);
        foreach ((string species, double startCount) in start)
        {
            if (startCount <= 0) continue;
            SpeciesDef def = Data.SpeciesById[species];

            // Grazers must survive realm-wide and not explode past 20× their start.
            if (def.Diet == Diet.Grazer)
            {
                Assert.True(end[species] > startCount * 0.05, $"{species} collapsed: {startCount:N0} → {end[species]:N0}");
                Assert.True(end[species] < startCount * 20, $"{species} exploded: {startCount:N0} → {end[species]:N0}");
            }
        }

        // Wolves are the main predator and should persist wherever there's prey.
        if (start.GetValueOrDefault("wolf") > 0)
            Assert.True(end["wolf"] > 0, "wolves went extinct");
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(7UL)]
    public void UnattendedBelieversGrowButNeedTheGodToAdvance(ulong seed)
    {
        Realm realm = RealmGenerator.Generate(Data, seed, "Growth", DateTimeOffset.UnixEpoch);
        double startPopulation = realm.TotalPopulation;

        TickEngine.Advance(realm, Data, 150 * Realm.TicksPerYear);

        Assert.True(realm.TotalPopulation > startPopulation * 1.5, $"population only reached {realm.TotalPopulation:N0}");
        // Every stage change needs the god's blessing ("ascend"), so nobody advances alone,
        // but the chronicle tells the player a settlement is ready.
        Assert.Equal(CivStage.Barbarian, realm.HighestStage);
        Assert.Contains(realm.Chronicle, e => e.Text.Contains("awaits your blessing"));
        Assert.True(realm.Coins > Data.Balance.StartingCoins, "no faith income");
        Assert.All(realm.Settlements, s => Assert.InRange(s.Stability, 0, 1));
    }

    [Fact]
    public void OvergrazingWithoutPredatorsIsSelfLimiting()
    {
        // Release a huge deer herd with no predators: vegetation crashes, then deer starve
        // back down to what the land supports instead of growing forever.
        Realm realm = RealmGenerator.Generate(Data, 9, "Graze", DateTimeOffset.UnixEpoch);
        realm.Species.RemoveAll(p => Data.SpeciesById[p.SpeciesId].Diet == Diet.Predator);
        Region home = realm.Regions[0];
        SpeciesPopulation deer = realm.Species.First(p => p.RegionId == home.Id && p.SpeciesId == "deer");
        deer.Count = home.AreaKm2 * 50; // far more than grassland can feed

        TickEngine.Advance(realm, Data, 50 * Realm.TicksPerYear);

        double capacity = Data.Biome(home.Biome).VegetationPerKm2 * home.AreaKm2;
        Assert.True(deer.Count < home.AreaKm2 * 20, $"deer never starved: {deer.Count:N0}");
        Assert.True(deer.Count > 0, "deer went extinct instead of settling");
        Assert.True(home.Vegetation > 0 && home.Vegetation <= capacity);
    }

    private static Dictionary<string, double> TotalsBySpecies(Realm realm) =>
        realm.Species.GroupBy(p => p.SpeciesId).ToDictionary(g => g.Key, g => g.Sum(p => p.Count));
}
