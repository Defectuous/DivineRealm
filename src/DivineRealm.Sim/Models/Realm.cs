using System.Text.Json.Serialization;
using DivineRealm.Sim.Core;

namespace DivineRealm.Sim.Models;

/// <summary>
/// A god's pocket world: the root object of a save file. Everything the
/// simulation needs to continue from this exact moment is reachable from here.
/// </summary>
public sealed class Realm
{
    /// <summary>Seasons per realm year. One tick is one season.</summary>
    public const int TicksPerYear = 4;

    /// <summary>
    /// Save format version. Bump it whenever the shape of saved data changes,
    /// so the loader can upgrade or reject old files instead of misreading them.
    /// </summary>
    public int SaveVersion { get; set; } = CurrentSaveVersion;
    public const int CurrentSaveVersion = 1;

    public required string Id { get; init; }
    public required string Name { get; set; }

    /// <summary>The seed the realm was created from. Kept for debugging and replays.</summary>
    public required ulong Seed { get; init; }

    /// <summary>
    /// Current position of the realm's random number generator, so a loaded realm
    /// rolls exactly the same numbers it would have without the save/load.
    /// </summary>
    public required Pcg32State RngState { get; set; }

    // ---- Time ----

    /// <summary>Seasons elapsed since the realm was created. Tick 0 = Spring of year 1.</summary>
    public long Tick { get; set; }

    // Computed properties (`=>` with no setter) are like Python's @property.
    // [JsonIgnore] is an attribute (like a decorator) that keeps them out of the
    // save file: they're derived from Tick, so storing them would only risk the
    // two disagreeing.
    [JsonIgnore] public long Year => Tick / TicksPerYear + 1;
    [JsonIgnore] public Season Season => (Season)(Tick % TicksPerYear);

    /// <summary>Time speed: 1 = normal (6 realm years per real day), 10 = ten times faster.</summary>
    public int SpeedMultiplier { get; set; } = 1;

    /// <summary>
    /// Real-world time the realm was last simulated up to. Offline catch-up runs the
    /// ticks between this and "now" when the realm is loaded.
    /// </summary>
    // DateTimeOffset is a timestamp that includes its UTC offset, like an aware
    // Python datetime. Always store UTC.
    public DateTimeOffset LastSimulatedUtc { get; set; }

    // ---- Identity ----

    public required RealmTalent Talent { get; init; }

    /// <summary>Rare second talent, unknown to the player until discovered. Usually null.</summary>
    public RealmTalent? HiddenTalent { get; init; }

    // ---- Contents ----

    public long Coins { get; set; }

    public List<Region> Regions { get; init; } = [];
    public List<Settlement> Settlements { get; init; } = [];
    public List<SpeciesPopulation> Species { get; init; } = [];
    public List<PlacedBuilding> Buildings { get; init; } = [];
    public List<ArmyUnit> Army { get; init; } = [];
    public Inventory Inventory { get; init; } = new();

    // ---- Convenience (computed, not saved) ----

    /// <summary>Total land area: the sum of all regions.</summary>
    // C# vs Python: `.Sum(r => r.AreaKm2)` is LINQ, like `sum(r.area_km2 for r in regions)`.
    // `r => ...` is a lambda, like `lambda r: ...`.
    [JsonIgnore] public double AreaKm2 => Regions.Sum(r => r.AreaKm2);

    /// <summary>Total believers across all settlements.</summary>
    [JsonIgnore] public double TotalPopulation => Settlements.Sum(s => s.Population);
}
