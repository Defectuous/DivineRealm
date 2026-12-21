using DivineRealm.Sim.Core;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Tests;

/// <summary>Hand-built realms for tests. Every field gets a non-default value so round-trips are meaningful.</summary>
public static class TestRealms
{
    public static Realm Sample()
    {
        var rng = new Pcg32(seed: 42);
        rng.NextUInt(); // move the RNG off its starting point so its saved state is non-trivial

        // C# vs Python: `new Realm { Id = ..., Name = ... }` is an "object initializer",
        // like calling Realm(id=..., name=...) with keyword arguments.
        var realm = new Realm
        {
            Id = "realm-test",
            Name = "Test Realm",
            Seed = 42,
            RngState = rng.GetState(),
            Tick = 13, // year 4, summer
            SpeedMultiplier = 10,
            LastSimulatedUtc = new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero),
            Talent = new RealmTalent("plant_growth", TalentGrade.B),
            HiddenTalent = new RealmTalent("divine_springs", TalentGrade.S),
            Coins = 1_234,
            Regions =
            [
                new Region { Id = "r1", Name = "Green Vale", Biome = Biome.Grassland, AreaKm2 = 60_000, NeighborIds = ["r2"] },
                new Region { Id = "r2", Name = "Old Wood", Biome = Biome.Forest, AreaKm2 = 40_000, NeighborIds = ["r1"] },
            ],
            Settlements =
            [
                new Settlement
                {
                    Id = "s1", Name = "Firsthearth", RegionId = "r1",
                    Population = 512.75, Stage = CivStage.Ancient, FoodStock = 900, Stability = 0.8,
                },
            ],
            Species =
            [
                new SpeciesPopulation { SpeciesId = "deer", RegionId = "r1", Count = 3_000.5 },
                new SpeciesPopulation { SpeciesId = "wolf", RegionId = "r2", Count = 120 },
            ],
            Buildings =
            [
                new PlacedBuilding { Id = "b1", BuildingId = "moon_pool", RegionId = "r2", PlacedAtTick = 4, NextOutputTick = 44 },
            ],
            Army =
            [
                new ArmyUnit { Id = "a1", Name = "Spearmen", RegionId = "r1", Count = 50, Tier = 2, GearId = "bronze_spear", FormationId = "phalanx" },
                new ArmyUnit { Id = "a2", Name = "Militia", RegionId = "r1", Count = 30 }, // no gear: GearId stays null
            ],
        };

        realm.Inventory.AddCards("oak_grove", 2);
        realm.Inventory.AddResource("dew", 3);
        return realm;
    }
}
