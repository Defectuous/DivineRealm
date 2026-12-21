using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Generation;

/// <summary>Creates a brand-new realm from a seed. The same seed always gives the same realm.</summary>
public static class RealmGenerator
{
    /// <param name="createdUtc">
    /// The real time of creation. Passed in rather than read from the clock, so the
    /// simulation library never depends on "now", which keeps it testable and deterministic.
    /// </param>
    public static Realm Generate(GameData data, ulong seed, string name, DateTimeOffset createdUtc)
    {
        BalanceDef bal = data.Balance;
        var rng = new Pcg32(seed);

        var realm = new Realm
        {
            Id = $"realm-{seed}",
            Name = name,
            Seed = seed,
            RngState = rng.GetState(), // overwritten at the end, after generation used the RNG
            LastSimulatedUtc = createdUtc,
            Talent = RollTalent(data, rng, hidden: false),
            HiddenTalent = rng.Chance(bal.HiddenTalentChance) ? RollTalent(data, rng, hidden: true) : null,
            Coins = bal.StartingCoins,
            SpeedMultiplier = bal.FreeStartSpeed, // the free fast start (see RealmStats.InFreeStart)
        };

        GenerateRegions(data, rng, realm);
        PopulateSpecies(data, rng, realm);

        // The first believers live in the first region, which is always fertile grassland.
        Region home = realm.Regions[0];
        int population = rng.NextInt(bal.StartingPopulationMin, bal.StartingPopulationMax + 1);
        realm.Settlements.Add(new Settlement
        {
            Id = realm.NewId("s"),
            Name = NameGenerator.SettlementName(rng),
            RegionId = home.Id,
            Population = population,
            FoodStock = (long)(population * bal.FoodPerPersonPerSeason * Realm.TicksPerYear), // a year of food
            Stability = 0.9,
        });

        realm.RngState = rng.GetState();
        realm.AddChronicle(
            $"The realm of {name} was born. {population} believers in {realm.Settlements[0].Name} began to pray to you. "
            + $"Time flows at x{bal.FreeStartSpeed}, free until your first blessing.",
            bal.ChronicleLength);
        return realm;
    }

    private static void GenerateRegions(GameData data, Pcg32 rng, Realm realm)
    {
        BalanceDef bal = data.Balance;
        int count = rng.NextInt(bal.RegionCountMin, bal.RegionCountMax + 1);
        double totalArea = bal.RealmAreaMinKm2 + rng.NextDouble() * (bal.RealmAreaMaxKm2 - bal.RealmAreaMinKm2);

        // ---- The land: an island of hexes with hills, rivers and a climate ----
        HexGrid grid = WorldGenerator.BuildTerrain(rng, WorldGenerator.LandHexTarget(bal, totalArea, count));

        // ---- Carve it into regions; some grow faster, so sizes vary ----
        double[] speeds = new double[count];
        for (int i = 0; i < count; i++) speeds[i] = 0.75 + rng.NextDouble() * 0.5;
        WorldGenerator.GrowRegions(grid, rng, count, speeds);
        count = grid.Owner.Max() + 1; // a tiny island could fit fewer regions than rolled

        // ---- How much of each biome's climate every region has ----
        Biome?[] hexBiomes = WorldGenerator.ClimateBiomes(grid);
        Biome[] allBiomes = Enum.GetValues<Biome>();
        var share = new double[count, allBiomes.Length]; // C# vs Python: a 2-D array, share[r, b]
        for (int r = 0; r < count; r++)
        {
            int hexes = 0;
            for (int i = 0; i < grid.Count; i++)
                if (grid.Owner[i] == r && hexBiomes[i] is Biome b) { share[r, (int)b]++; hexes++; }
            for (int b = 0; b < allBiomes.Length; b++) share[r, b] /= Math.Max(1, hexes);
        }

        // ---- The home region (always first, always grassland) is the grassiest one ----
        int home = Enumerable.Range(0, count).OrderByDescending(r => share[r, (int)Biome.Grassland]).ThenBy(r => r).First();
        if (home != 0)
        {
            for (int i = 0; i < grid.Count; i++)
                grid.Owner[i] = grid.Owner[i] == home ? 0 : grid.Owner[i] == 0 ? home : grid.Owner[i];
            for (int b = 0; b < allBiomes.Length; b++)
                (share[0, b], share[home, b]) = (share[home, b], share[0, b]);
        }

        // ---- Biomes for the other regions ----
        // generationWeight in biomes.json says how common each biome should be. Each biome gets
        // that share of the regions, handed to the regions where its climate is strongest, so a
        // desert region is where the desert actually is. Regions left over take their most
        // common climate.
        var regionBiomes = new Biome?[count];
        regionBiomes[0] = Biome.Grassland;
        int[] quota = WorldGenerator.Apportion(allBiomes.Select(b => data.Biome(b).GenerationWeight).ToArray(), count - 1);
        var candidates = new List<(int Region, int Biome, double Share)>();
        for (int r = 1; r < count; r++)
            for (int b = 0; b < allBiomes.Length; b++)
                if (share[r, b] >= 0.08) candidates.Add((r, b, share[r, b]));
        foreach ((int r, int b, _) in candidates.OrderByDescending(c => c.Share).ThenBy(c => c.Region).ThenBy(c => c.Biome))
        {
            if (regionBiomes[r] is not null || quota[b] <= 0) continue;
            regionBiomes[r] = allBiomes[b];
            quota[b]--;
        }
        for (int r = 1; r < count; r++)
            regionBiomes[r] ??= allBiomes[Enumerable.Range(0, allBiomes.Length).OrderByDescending(b => share[r, b]).ThenBy(b => b).First()];

        // ---- Paint each hex with its region's biome ----
        // Real peaks stay mountains, and grassland and forest may mingle inside each other's
        // regions; otherwise a hex shows its region, so the map reads as clear biome zones.
        for (int i = 0; i < grid.Count; i++)
        {
            if (grid.Owner[i] < 0 || hexBiomes[i] is not Biome own) continue;
            Biome region = regionBiomes[grid.Owner[i]]!.Value;
            bool mixedWoods = region is Biome.Grassland or Biome.Forest && own is Biome.Grassland or Biome.Forest;
            if (grid.Terrain[i] == HexTerrain.Mountains) hexBiomes[i] = Biome.Mountain;
            else if (!mixedWoods) hexBiomes[i] = region;
        }
        // ---- Create the regions. Area follows hex count ----
        int landHexes = grid.LandHexes().Count();
        for (int r = 0; r < count; r++)
        {
            Biome biome = regionBiomes[r]!.Value;
            int hexes = grid.Owner.Count(o => o == r);
            double area = Math.Round(totalArea * hexes / landHexes);
            realm.Regions.Add(new Region
            {
                Id = realm.NewId("r"),
                Name = NameGenerator.RegionName(rng, biome),
                Biome = biome,
                AreaKm2 = area,
                Vegetation = data.Biome(biome).VegetationPerKm2 * area * 0.8,
            });
        }


        WorldGenerator.Finish(realm, grid, hexBiomes);
    }

    private static void PopulateSpecies(GameData data, Pcg32 rng, Realm realm)
    {
        foreach (Region region in realm.Regions)
            foreach (SpeciesDef species in data.Species)
            {
                if (!species.Biomes.Contains(region.Biome)) continue;
                double count = Math.Round(species.StartDensityPerKm2 * region.AreaKm2 * (0.5 + rng.NextDouble()));
                realm.Species.Add(new SpeciesPopulation { SpeciesId = species.Id, RegionId = region.Id, Count = count });
            }
    }

    private static RealmTalent RollTalent(GameData data, Pcg32 rng, bool hidden)
    {
        List<TalentDef> options = data.Talents.Where(t => t.Hidden == hidden).ToList();
        if (options.Count == 0) options = data.Talents.ToList(); // no hidden talents defined: use any

        TalentDef talent = options[rng.NextInt(options.Count)];
        var grade = (TalentGrade)WeightedIndex(rng, data.Balance.TalentGradeWeights);
        return new RealmTalent(talent.Id, grade);
    }

    /// <summary>Picks an index with probability proportional to its weight.</summary>
    public static int WeightedIndex(Pcg32 rng, IReadOnlyList<double> weights)
    {
        double total = weights.Sum();
        double roll = rng.NextDouble() * total;
        for (int i = 0; i < weights.Count; i++)
        {
            roll -= weights[i];
            if (roll < 0) return i;
        }
        return weights.Count - 1; // only reached through floating-point rounding
    }
}
