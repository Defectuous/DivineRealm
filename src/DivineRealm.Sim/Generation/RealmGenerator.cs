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
            $"The realm of {name} was born. {population} believers in {realm.Settlements[0].Name} began to pray to you.",
            bal.ChronicleLength);
        return realm;
    }

    private static void GenerateRegions(GameData data, Pcg32 rng, Realm realm)
    {
        BalanceDef bal = data.Balance;
        int count = rng.NextInt(bal.RegionCountMin, bal.RegionCountMax + 1);
        double totalArea = bal.RealmAreaMinKm2 + rng.NextDouble() * (bal.RealmAreaMaxKm2 - bal.RealmAreaMinKm2);

        // Split the area unevenly: each region gets a random weight between 0.5 and 1.5.
        double[] weights = new double[count];
        for (int i = 0; i < count; i++) weights[i] = 0.5 + rng.NextDouble();
        double weightSum = weights.Sum();

        for (int i = 0; i < count; i++)
        {
            Biome biome = i == 0 ? Biome.Grassland : PickBiome(data, rng);
            double area = Math.Round(totalArea * weights[i] / weightSum);
            realm.Regions.Add(new Region
            {
                Id = realm.NewId("r"),
                Name = NameGenerator.RegionName(rng, biome),
                Biome = biome,
                AreaKm2 = area,
                Vegetation = data.Biome(biome).VegetationPerKm2 * area * 0.8,
            });
        }

        // Connect the regions: first a random tree (so every region is reachable),
        // then a few extra borders so the map isn't just a chain.
        for (int i = 1; i < count; i++)
            Connect(realm.Regions[i], realm.Regions[rng.NextInt(i)]);

        for (int extra = 0; extra < count / 3; extra++)
        {
            Region a = realm.Regions[rng.NextInt(count)];
            Region b = realm.Regions[rng.NextInt(count)];
            if (a != b) Connect(a, b);
        }
    }

    private static void Connect(Region a, Region b)
    {
        if (!a.NeighborIds.Contains(b.Id)) a.NeighborIds.Add(b.Id);
        if (!b.NeighborIds.Contains(a.Id)) b.NeighborIds.Add(a.Id);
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

    private static Biome PickBiome(GameData data, Pcg32 rng)
    {
        int index = WeightedIndex(rng, data.Biomes.Select(b => b.GenerationWeight).ToList());
        return data.Biomes[index].Biome;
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
