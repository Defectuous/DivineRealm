using DivineRealm.Data;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

namespace DivineRealm.Sim.Tests.Generation;

public class WorldGeneratorTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();
    private static readonly DateTimeOffset Created = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Realm NewRealm(ulong seed) => RealmGenerator.Generate(Data, seed, "World", Created);

    [Fact]
    public void LandIsOneIslandSurroundedByOcean()
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            WorldMap map = NewRealm(seed).Map!;

            // The outer ring of hexes is all ocean.
            for (int i = 0; i < map.Count; i++)
            {
                int col = i % map.Width, row = i / map.Width;
                if (col == 0 || row == 0 || col == map.Width - 1 || row == map.Height - 1)
                    Assert.Equal(HexTerrain.Ocean, map.TerrainAt(i));
            }

            // Every land hex can be reached from every other over land.
            List<int> land = Enumerable.Range(0, map.Count).Where(map.IsLand).ToList();
            Assert.Equal(land.Count, Reachable(map, land[0], map.IsLand).Count);
        }
    }

    [Fact]
    public void RegionsAreContiguousAndMatchTheMap()
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            Realm realm = NewRealm(seed);
            AssertRegionsMatchMap(realm);
        }
    }

    [Fact]
    public void RiversFlowToWater()
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            WorldMap map = NewRealm(seed).Map!;
            for (int i = 0; i < map.Count; i++)
            {
                if (map.FlowAt(i) < 0) continue;
                Assert.True(map.IsLand(i), "rivers only run over land");

                // Follow the river downstream: it must reach water without looping.
                int current = i;
                for (int steps = 0; ; steps++)
                {
                    Assert.True(steps < map.Count, "river loops forever");
                    int next = map.Neighbor(current, map.FlowAt(current));
                    Assert.True(next >= 0, "river runs off the map");
                    if (!map.IsLand(next)) break;
                    Assert.True(map.FlowAt(next) >= 0, "river stops on dry land");
                    current = next;
                }
            }
        }
    }

    [Fact]
    public void SomeRealmsHaveRiversLakesAndMountains()
    {
        int rivers = 0, lakes = 0, mountains = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            WorldMap map = NewRealm(seed).Map!;
            if (map.Rivers.Any(c => c != '-')) rivers++;
            if (map.Terrain.Contains('o')) lakes++;
            if (map.Terrain.Contains('^')) mountains++;
        }
        Assert.True(rivers >= 25, $"only {rivers}/30 realms have rivers");
        Assert.True(mountains >= 25, $"only {mountains}/30 realms have mountains");
        Assert.True(lakes >= 3, $"only {lakes}/30 realms have lakes");
    }

    [Fact]
    public void HexBiomesAgreeWithTheirRegion()
    {
        // A hex shows its region's biome, except peaks (mountain) and grassland/forest mixing.
        for (ulong seed = 1; seed <= 30; seed++)
        {
            Realm realm = NewRealm(seed);
            WorldMap map = realm.Map!;
            for (int i = 0; i < map.Count; i++)
            {
                if (!map.IsLand(i)) continue;
                Biome hex = map.BiomeAt(i)!.Value;
                Biome region = realm.Regions[map.OwnerAt(i)].Biome;
                bool woods = region is Biome.Grassland or Biome.Forest && hex is Biome.Grassland or Biome.Forest;
                Assert.True(hex == region || hex == Biome.Mountain || woods, $"seed {seed} hex {i}: {hex} in a {region} region");
            }
        }
    }

    [Fact]
    public void MapSurvivesSaveAndLoad()
    {
        Realm realm = NewRealm(5);
        string json = RealmSerializer.ToJson(realm);
        Realm loaded = RealmSerializer.FromJson(json);

        Assert.Equal(realm.Map!.Terrain, loaded.Map!.Terrain);
        Assert.Equal(realm.Map.Owners, loaded.Map.Owners);
        Assert.Equal(realm.Regions[0].Features, loaded.Regions[0].Features); // records compare by value
        Assert.Equal(json, RealmSerializer.ToJson(loaded));
    }

    // ================================================================ Old realms

    [Fact]
    public void OldRealmGetsAMapAroundItsRegions()
    {
        Realm realm = TestRealms.Sample(); // hand-built, no map, like a save from before maps
        Assert.Null(realm.Map);

        Assert.True(WorldGenerator.EnsureMap(realm, Data));
        Assert.False(WorldGenerator.EnsureMap(realm, Data)); // only once

        // Same regions, same biomes and areas; borders come from the map.
        Assert.Equal(["r1", "r2"], realm.Regions.Select(r => r.Id));
        Assert.Equal(Biome.Grassland, realm.Regions[0].Biome);
        Assert.Equal(60_000, realm.Regions[0].AreaKm2);
        Assert.Equal(["r2"], realm.Regions[0].NeighborIds);
        AssertRegionsMatchMap(realm);

        // Hex shares follow area: r1 is 60% of the realm.
        double share = (double)realm.Regions[0].Features!.Hexes / realm.Regions.Sum(r => r.Features!.Hexes);
        Assert.InRange(share, 0.55, 0.65);
    }

    [Fact]
    public void RebuiltMapKeepsRegionsAndMostBorders()
    {
        int kept = 0, total = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            Realm realm = NewRealm(seed);
            var biomes = realm.Regions.Select(r => r.Biome).ToList();
            var oldBorders = BorderPairs(realm);

            // Pretend it's an old save: no map, no features.
            realm.Map = null;
            foreach (Region r in realm.Regions) r.Features = null;
            Assert.True(WorldGenerator.EnsureMap(realm, Data));

            Assert.Equal(biomes, realm.Regions.Select(r => r.Biome));
            AssertRegionsMatchMap(realm);
            var newBorders = BorderPairs(realm);
            kept += oldBorders.Count(newBorders.Contains);
            total += oldBorders.Count;
        }
        Assert.True(kept >= total * 0.6, $"only {kept} of {total} old borders kept");
    }

    [Fact]
    public void RebuildingIsDeterministic()
    {
        Realm a = TestRealms.Sample(), b = TestRealms.Sample();
        WorldGenerator.EnsureMap(a, Data);
        WorldGenerator.EnsureMap(b, Data);
        Assert.Equal(RealmSerializer.ToJson(a), RealmSerializer.ToJson(b));
    }

    // ================================================================ Terrain effects

    [Fact]
    public void TerrainGivesCappedBonuses()
    {
        Realm realm = TestRealms.Sample();
        Dictionary<string, Modifiers> before = ModifierCalculator.Compute(realm, Data); // talents, buildings...

        // r1: a river through half its hexes; r2: all mountains.
        realm.Regions[0].Features = new RegionFeatures { Hexes = 10, River = 5 };
        realm.Regions[1].Features = new RegionFeatures { Hexes = 10, Mountains = 10 };
        Dictionary<string, Modifiers> after = ModifierCalculator.Compute(realm, Data);

        double Gain(string region, EffectType type) => after[region][type] - before[region][type]; // a local function

        // River: 50% share × 100 = 50, capped at 25. Mountains: 100% × 150 = 150, capped at 40.
        Assert.Equal(25, Gain("r1", EffectType.FoodProductionPct), precision: 6);
        Assert.Equal(40, Gain("r2", EffectType.DefensePct), precision: 6);
        Assert.Equal(0, Gain("r2", EffectType.FoodProductionPct), precision: 6);
    }

    [Fact]
    public void ApportionAddsUpAndFollowsWeights()
    {
        int[] parts = WorldGenerator.Apportion([60_000, 40_000], 10);
        Assert.Equal([6, 4], parts);

        parts = WorldGenerator.Apportion([1, 1, 1], 100);
        Assert.Equal(100, parts.Sum());

        parts = WorldGenerator.Apportion([1000, 1], 5);
        Assert.Equal(5, parts.Sum());
        Assert.True(parts[1] >= 1, "every region gets at least one hex");
    }

    // ================================================================ Helpers

    private static void AssertRegionsMatchMap(Realm realm)
    {
        WorldMap map = realm.Map!;
        for (int r = 0; r < realm.Regions.Count; r++)
        {
            Region region = realm.Regions[r];
            List<int> hexes = Enumerable.Range(0, map.Count).Where(i => map.OwnerAt(i) == r).ToList();

            Assert.NotEmpty(hexes);
            Assert.Equal(hexes.Count, region.Features!.Hexes);
            Assert.All(hexes, i => Assert.True(map.IsLand(i)));

            // Contiguous: every hex reachable from the first without leaving the region.
            int index = r;
            Assert.Equal(hexes.Count, Reachable(map, hexes[0], i => map.OwnerAt(i) == index).Count);

            // Borders: exactly the regions sharing a hex edge, listed both ways.
            var touching = new HashSet<string>();
            foreach (int i in hexes)
                for (int d = 0; d < 6; d++)
                {
                    int n = map.Neighbor(i, d);
                    if (n >= 0 && map.OwnerAt(n) >= 0 && map.OwnerAt(n) != r) touching.Add(realm.Regions[map.OwnerAt(n)].Id);
                }
            Assert.Equal(touching.Order(), region.NeighborIds.Order());
            foreach (string id in region.NeighborIds)
                Assert.Contains(region.Id, realm.FindRegion(id)!.NeighborIds);
        }

        // Every land hex belongs to a region.
        for (int i = 0; i < map.Count; i++)
            Assert.Equal(map.IsLand(i), map.OwnerAt(i) >= 0);
    }

    private static HashSet<int> Reachable(WorldMap map, int start, Func<int, bool> include)
    {
        var seen = new HashSet<int> { start };
        var stack = new Stack<int>([start]);
        while (stack.Count > 0)
        {
            int i = stack.Pop();
            for (int d = 0; d < 6; d++)
            {
                int n = map.Neighbor(i, d);
                if (n >= 0 && include(n) && seen.Add(n)) stack.Push(n);
            }
        }
        return seen;
    }

    private static HashSet<(string, string)> BorderPairs(Realm realm) =>
        realm.Regions.SelectMany(r => r.NeighborIds.Where(n => string.CompareOrdinal(r.Id, n) < 0).Select(n => (r.Id, n))).ToHashSet();
}
