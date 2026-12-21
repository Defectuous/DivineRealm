// Temporary demo for Phase 1 step 2: builds a tiny realm, saves it, loads it back,
// and prints a summary. Replaced by the real interactive CLI in a later step.
//
// C# vs Python: this file uses "top-level statements". There's no class or Main()
// to write; the code just runs top to bottom, like a Python script.

using DivineRealm.Sim.Core;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

const ulong seed = 2026;
var rng = new Pcg32(seed);

var realm = new Realm
{
    Id = "demo",
    Name = "Demo Realm",
    Seed = seed,
    RngState = rng.GetState(),
    LastSimulatedUtc = DateTimeOffset.UtcNow,
    Talent = new RealmTalent("plant_growth", TalentGrade.C),
    Coins = 100,
    Regions =
    [
        new Region { Id = "r1", Name = "Green Vale", Biome = Biome.Grassland, AreaKm2 = 80_000, NeighborIds = ["r2"] },
        new Region { Id = "r2", Name = "Old Wood", Biome = Biome.Forest, AreaKm2 = 45_000, NeighborIds = ["r1"] },
    ],
    Settlements =
    [
        new Settlement { Id = "s1", Name = "Firsthearth", RegionId = "r1", Population = 150, FoodStock = 300 },
    ],
    Species =
    [
        new SpeciesPopulation { SpeciesId = "deer", RegionId = "r1", Count = 2_000 },
        new SpeciesPopulation { SpeciesId = "wolf", RegionId = "r2", Count = 60 },
    ],
};

const string path = "saves/demo-realm.json";
RealmSerializer.Save(realm, path);
Realm loaded = RealmSerializer.Load(path);

// $"..." is an interpolated string, like a Python f-string. ":N0" formats a
// number with thousands separators and no decimals, like f"{x:,.0f}".
Console.WriteLine($"Saved and reloaded '{loaded.Name}' from {Path.GetFullPath(path)}");
Console.WriteLine($"  Year {loaded.Year}, {loaded.Season}   Coins: {loaded.Coins:N0}");
Console.WriteLine($"  Area: {loaded.AreaKm2:N0} km² in {loaded.Regions.Count} regions");
Console.WriteLine($"  Believers: {loaded.TotalPopulation:N0} in {loaded.Settlements.Count} settlement(s)");
Console.WriteLine($"  Talent: {loaded.Talent.TalentId} ({loaded.Talent.Grade})");
