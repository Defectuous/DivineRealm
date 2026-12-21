// BalanceRunner: simulates a realm for many years and writes one CSV row per year,
// so balance can be charted in a spreadsheet.
//
// Usage:
//   dotnet run --project tools/BalanceRunner -- [--years 1000] [--seed 1] [--strategy idle|scripted] [--out balance.csv]

using System.Globalization;
using System.Text;
using DivineRealm.Data;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;

// ---- Parse arguments (simple "--name value" pairs) ----
var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (int i = 0; i + 1 < args.Length; i += 2)
    options[args[i].TrimStart('-')] = args[i + 1];

int years = int.Parse(options.GetValueOrDefault("years", "1000"));
ulong seed = ulong.Parse(options.GetValueOrDefault("seed", "1"));
string strategyName = options.GetValueOrDefault("strategy", "scripted");
string outPath = options.GetValueOrDefault("out", "balance.csv");

GameData data = GameDataLoader.LoadDefault();
Realm realm = RealmGenerator.Generate(data, seed, "Balance Realm", DateTimeOffset.UnixEpoch);
IStrategy strategy = Strategies.Create(strategyName);

// ---- CSV header: fixed columns, then one column per species ----
// C# vs Python: StringBuilder is an efficient way to build a big string piece by
// piece, like appending to a list and calling "".join() at the end.
var csv = new StringBuilder();
List<string> speciesIds = data.Species.Select(s => s.Id).ToList();
csv.AppendLine(string.Join(",",
    new[] { "year", "coins", "faith_per_day", "population", "settlements", "highest_stage", "soldiers", "army_power", "vegetation_pct", "food_stock", "knowledge", "livestock" }
    .Concat(speciesIds)));

Console.WriteLine($"Seed {seed}, strategy '{strategyName}', {realm.Regions.Count} regions, {realm.AreaKm2:N0} km², talent {realm.Talent.TalentId} ({realm.Talent.Grade})");

for (int year = 1; year <= years; year++)
{
    strategy.Act(realm, data);
    TickEngine.Advance(realm, data, Realm.TicksPerYear);

    double vegCapacity = realm.Regions.Sum(r => data.Biome(r.Biome).VegetationPerKm2 * r.AreaKm2);
    var row = new List<string>
    {
        year.ToString(),
        realm.Coins.ToString(),
        F(RealmStats.FaithPerDay(realm, data)),
        F(realm.TotalPopulation),
        realm.Settlements.Count.ToString(),
        realm.HighestStage.ToString(),
        realm.Army.Sum(u => u.Count).ToString(),
        F(RealmStats.ArmyPower(realm, data)),
        F(100 * realm.Regions.Sum(r => r.Vegetation) / vegCapacity),
        realm.Settlements.Sum(s => s.FoodStock).ToString(),
        F(realm.Settlements.Sum(s => s.Knowledge)),
        F(realm.Herds.Sum(h => h.Count)),
    };
    foreach (string id in speciesIds)
        row.Add(F(realm.Species.Where(p => p.SpeciesId == id).Sum(p => p.Count)));
    csv.AppendLine(string.Join(",", row));

    if (year % 50 == 0 || year == years)
        Console.WriteLine($"Year {year,5}: pop {realm.TotalPopulation,12:N0}  settlements {realm.Settlements.Count,3}  " +
                          $"stage {realm.HighestStage,-11} faith/day {RealmStats.FaithPerDay(realm, data),14:N1}  coins {realm.Coins,14:N0}");
}

File.WriteAllText(outPath, csv.ToString());
Console.WriteLine($"Wrote {years} rows to {Path.GetFullPath(outPath)}");

if (options.ContainsKey("dump"))
{
    // Per-region detail at the end of the run, for debugging the ecosystem.
    foreach (Region r in realm.Regions)
    {
        double cap = data.Biome(r.Biome).VegetationPerKm2 * r.AreaKm2;
        Console.WriteLine($"{r.Id} {r.Name} ({r.Biome}, {r.AreaKm2:N0} km²) vegetation {r.Vegetation:N0}/{cap:N0}");
        foreach (SpeciesPopulation p in realm.Species.Where(p => p.RegionId == r.Id))
            Console.WriteLine($"    {p.SpeciesId,-14} {p.Count,14:N1}");
    }

    Console.WriteLine("Chronicle (last 25):");
    foreach (ChronicleEntry e in realm.Chronicle.TakeLast(25))
        Console.WriteLine($"  {Realm.FormatTick(e.Tick)}: {e.Text}");
}

// Numbers in CSV always use "." as the decimal point, whatever the PC's language settings.
static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

/// <summary>A scripted "player" that acts once per realm year.</summary>
// C# vs Python: an `interface` is a contract: a list of methods a class promises to
// have, like a typing.Protocol or an abstract base class with only abstract methods.
interface IStrategy
{
    void Act(Realm realm, GameData data);
}

/// <summary>Does nothing: shows how a realm develops on its own.</summary>
sealed class IdleStrategy : IStrategy
{
    public void Act(Realm realm, GameData data) { }
}

/// <summary>
/// A simple, sensible god: sells resources, builds a standard set of buildings in
/// every settled region as soon as it can afford them, and founds cities when a
/// stage needs more settlements.
/// </summary>
sealed class ScriptedStrategy : IStrategy
{
    // Buildings to have in every region with believers, in priority order.
    private static readonly string[] PerRegion =
    [
        "berry_thicket", "shrine", "granary", "healer_hut", "school", "wheat_field", "temple", "library",
        "orchard", "aqueduct", "observatory", "grand_cathedral", "university", "celestial_spire", "world_tree",
        "sky_gardens", "hall_of_ancestors", "grand_archive", "divine_throne",
    ];

    // Livestock cards, best first; the first one a settlement can keep is used.
    private static readonly string[] LivestockCards = ["cattle_herd", "pig_sty", "sheep_flock", "goat_herd"];

    public void Act(Realm realm, GameData data)
    {
        // 0. Bless every settlement that is ready to advance.
        foreach (Settlement s in realm.Settlements.ToList())
            GodActions.Ascend(realm, data, s.Id);

        // 1. Sell everything buildings and herds produced.
        foreach ((string id, long amount) in realm.Inventory.Resources.ToList())
            GodActions.Sell(realm, data, id, amount);

        // 2. Build up each settled region.
        List<string> settled = realm.Settlements.Select(s => s.RegionId).Distinct().ToList();
        foreach (string regionId in settled)
            foreach (string itemId in PerRegion)
            {
                string buildingId = data.ShopItemsById[itemId].GrantsId;
                if (!realm.Buildings.Any(b => b.RegionId == regionId && b.BuildingId == buildingId))
                    BuyAndPlace(realm, data, itemId, regionId);
            }

        // 2b. Keep each settlement's herds at least half full, so believers hunt less.
        foreach (Settlement s in realm.Settlements.ToList())
            foreach (string card in LivestockCards)
            {
                LivestockDef def = data.LivestockById[data.ShopItemsById[card].GrantsId];
                Biome biome = realm.FindRegion(s.RegionId)!.Biome;
                if (!def.Biomes.Contains(biome) || s.Stage < def.MinStage) continue;
                double herd = realm.Herds.Where(h => h.SettlementId == s.Id && h.LivestockId == def.Id).Sum(h => h.Count);
                if (herd < s.Population * def.HeadsPerPerson * 0.5)
                    BuyAndPlace(realm, data, card, s.Id);
                break;
            }

        // 3. One Moon Pool, for the dew.
        if (settled.Count > 0 && !realm.Buildings.Any(b => b.BuildingId == "moon_pool"))
            BuyAndPlace(realm, data, "moon_pool", settled[0]);

        // 4. Found a city when the next stage needs more settlements.
        Settlement? biggest = realm.Settlements.MaxBy(s => s.Population);
        if (biggest is null) return;
        bool needsSettlements = ExpansionSystem.MissingRequirements(realm, data, biggest)
            .Any(m => m.StartsWith("settlements in realm"));
        if (needsSettlements)
        {
            Region home = realm.FindRegion(biggest.RegionId)!;
            string? empty = home.NeighborIds.FirstOrDefault(id => realm.Settlements.All(s => s.RegionId != id));
            if (empty is not null)
                GodActions.IssueCommand(realm, data, "found_city", empty);
        }
    }

    private static void BuyAndPlace(Realm realm, GameData data, string itemId, string target)
    {
        if (GodActions.Buy(realm, data, itemId).Success)
            GodActions.Place(realm, data, itemId, target);
    }
}

static class Strategies
{
    public static IStrategy Create(string name) => name.ToLowerInvariant() switch
    {
        "idle" => new IdleStrategy(),
        "scripted" => new ScriptedStrategy(),
        _ => throw new ArgumentException($"Unknown strategy '{name}'. Use idle or scripted."),
    };
}
