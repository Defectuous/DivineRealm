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
    /// Faith is defined "per 24 seasons" in stages.json (one real day back when a season was
    /// an hour). Each season pays 1/24 of it, whatever a season's real length, so the realm's
    /// own economy doesn't change when the pace does. The real length of a season is
    /// BalanceDef.SeasonRealMinutes.
    /// </summary>
    public const int FaithSeasonsPerDay = 24;

    /// <summary>
    /// Save format version. Bump it whenever the shape of saved data changes,
    /// so the loader can upgrade or reject old files instead of misreading them.
    /// </summary>
    public int SaveVersion { get; set; } = CurrentSaveVersion;
    // 2: added Map and Region.Features. Version 1 saves still load; they get a map built on load.
    // 3: added BattleReports and Npc. Older saves load with none.
    public const int CurrentSaveVersion = 3;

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

    /// <summary>Time speed: 1 = normal (one season per BalanceDef.SeasonRealMinutes), 10 = ten times faster.</summary>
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

    /// <summary>Set for an NPC god's realm (how it plays); null for a player's.</summary>
    public NpcProfile? Npc { get; set; }

    /// <summary>Rare second talent, unknown to the player until discovered. Usually null.</summary>
    public RealmTalent? HiddenTalent { get; init; }

    // ---- Contents ----

    public long Coins { get; set; }

    /// <summary>Fraction of a coin earned but not yet paid out (coins are whole numbers).</summary>
    public double CoinFraction { get; set; }

    /// <summary>The Growth Road Tier 10 settlements will advance into, once the god chooses one.</summary>
    public CivStage? ChosenRoad { get; set; }

    /// <summary>When the god first reached Demigod status (faith ≥ 1,000 coins/day), or null.</summary>
    public long? DemigodSinceTick { get; set; }

    /// <summary>Next number for each id prefix ("s" → s1, s2, ...), so ids are never reused.</summary>
    public Dictionary<string, int> IdCounters { get; init; } = [];

    public List<Region> Regions { get; init; } = [];

    /// <summary>The hex map the regions are drawn from. Null only in saves from before maps existed.</summary>
    public WorldMap? Map { get; set; }
    public List<Settlement> Settlements { get; init; } = [];
    public List<SpeciesPopulation> Species { get; init; } = [];
    public List<Herd> Herds { get; init; } = [];
    public List<PlacedBuilding> Buildings { get; init; } = [];
    public List<ArmyUnit> Army { get; init; } = [];
    public Inventory Inventory { get; init; } = new();
    public List<ActiveCommand> ActiveCommands { get; init; } = [];

    /// <summary>Recent history, oldest first. Trimmed to BalanceDef.ChronicleLength.</summary>
    public List<ChronicleEntry> Chronicle { get; init; } = [];

    /// <summary>Battles this realm fought, oldest first. Trimmed to CombatDef.ReportsKept.</summary>
    public List<BattleReport> BattleReports { get; init; } = [];

    // ---- Helpers ----

    /// <summary>Makes a new unique id with the given prefix: "s" → "s1", then "s2", ...</summary>
    public string NewId(string prefix)
    {
        int next = IdCounters.GetValueOrDefault(prefix) + 1;
        IdCounters[prefix] = next;
        return prefix + next;
    }

    /// <summary>Adds a chronicle entry at the current tick, dropping the oldest beyond maxLength.</summary>
    public void AddChronicle(string text, int maxLength)
    {
        Chronicle.Add(new ChronicleEntry(Tick, text));
        if (Chronicle.Count > maxLength)
            Chronicle.RemoveRange(0, Chronicle.Count - maxLength);
    }

    // C# vs Python: FirstOrDefault(pred) is like next((x for x in items if pred(x)), None).
    // StringComparison.OrdinalIgnoreCase lets players type "S1" or "s1".
    public Region? FindRegion(string id) => Regions.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    public Settlement? FindSettlement(string id) => Settlements.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    public ArmyUnit? FindUnit(string id) => Army.FirstOrDefault(u => u.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Formats a tick as "Year 12, Winter".</summary>
    public static string FormatTick(long tick) => $"Year {tick / TicksPerYear + 1}, {(Season)(tick % TicksPerYear)}";

    // ---- Convenience (computed, not saved) ----

    /// <summary>The most advanced stage any settlement has reached (gates the shop).</summary>
    [JsonIgnore]
    public CivStage HighestStage => Settlements.Count == 0 ? CivStage.Barbarian : Settlements.Max(s => s.Stage);

    /// <summary>Total land area: the sum of all regions.</summary>
    // C# vs Python: `.Sum(r => r.AreaKm2)` is LINQ, like `sum(r.area_km2 for r in regions)`.
    // `r => ...` is a lambda, like `lambda r: ...`.
    [JsonIgnore] public double AreaKm2 => Regions.Sum(r => r.AreaKm2);

    /// <summary>Total believers across all settlements.</summary>
    [JsonIgnore] public double TotalPopulation => Settlements.Sum(s => s.Population);
}
