using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>
/// Everything one tick needs, gathered once: the realm, the rules, the random
/// generator, and lookups built for speed. Each system (ecosystem, settlements, ...)
/// receives this instead of a long list of parameters.
/// </summary>
public sealed class TickContext
{
    public Realm Realm { get; }
    public GameData Data { get; }
    public BalanceDef Balance => Data.Balance;
    public Pcg32 Rng { get; }

    /// <summary>The current season, as an index into BalanceDef's season lists (0 = Spring).</summary>
    public int SeasonIndex { get; }

    /// <summary>Total active effects per region id.</summary>
    public Dictionary<string, Modifiers> Mods { get; }

    private readonly Dictionary<string, Region> _regions;
    private readonly Dictionary<string, List<SpeciesPopulation>> _speciesByRegion;

    /// <summary>Chronicle entries written during this tick.</summary>
    public List<ChronicleEntry> NewEntries { get; } = [];

    public TickContext(Realm realm, GameData data, Pcg32 rng)
    {
        Realm = realm;
        Data = data;
        Rng = rng;
        SeasonIndex = (int)realm.Season;
        Mods = ModifierCalculator.Compute(realm, data);
        _regions = realm.Regions.ToDictionary(r => r.Id);

        // Group species by region, keeping the realm's list order (determinism).
        _speciesByRegion = realm.Regions.ToDictionary(r => r.Id, _ => new List<SpeciesPopulation>());
        foreach (SpeciesPopulation pop in realm.Species)
            if (_speciesByRegion.TryGetValue(pop.RegionId, out var list))
                list.Add(pop);

        // Herds live where their settlement lives.
        _settlements = realm.Settlements.ToDictionary(s => s.Id);
        _herdsByRegion = realm.Regions.ToDictionary(r => r.Id, _ => new List<Herd>());
        foreach (Herd herd in realm.Herds)
            if (_settlements.TryGetValue(herd.SettlementId, out Settlement? owner))
                _herdsByRegion[owner.RegionId].Add(herd);
    }

    private readonly Dictionary<string, Settlement> _settlements;
    private readonly Dictionary<string, List<Herd>> _herdsByRegion;

    public Region Region(string id) => _regions[id];

    public IReadOnlyList<SpeciesPopulation> SpeciesIn(string regionId) => _speciesByRegion[regionId];

    /// <summary>Livestock herds kept by settlements in this region.</summary>
    public IReadOnlyList<Herd> HerdsIn(string regionId) => _herdsByRegion[regionId];

    /// <summary>The settlement with this id, or null if it no longer exists.</summary>
    public Settlement? Settlement(string id) => _settlements.GetValueOrDefault(id);

    /// <summary>Writes a line to the realm's chronicle.</summary>
    public void Log(string text)
    {
        Realm.AddChronicle(text, Balance.ChronicleLength);
        NewEntries.Add(Realm.Chronicle[^1]); // [^1] is the last item, like Python's [-1]
    }

    /// <summary>People living in a region (all settlements there).</summary>
    public double RegionPopulation(string regionId)
    {
        double total = 0;
        foreach (Settlement s in Realm.Settlements)
            if (s.RegionId == regionId) total += s.Population;
        return total;
    }

    /// <summary>How many people a region can house at a given stage.</summary>
    public double Housing(Region region, CivStage stage) =>
        Data.Biome(region.Biome).PeoplePerKm2 * region.AreaKm2 * Data.Stage(stage).HousingMultiplier;

    /// <summary>Crowding for a settlement: region population ÷ housing at its stage. Above 1 = overcrowded.</summary>
    public double Crowding(Settlement s)
    {
        double housing = Housing(Region(s.RegionId), s.Stage);
        return housing > 0 ? RegionPopulation(s.RegionId) / housing : 10;
    }
}
