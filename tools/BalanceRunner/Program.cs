// BalanceRunner: simulates a realm for many years and writes one CSV row per year,
// so balance can be charted in a spreadsheet.
//
// Usage:
//   dotnet run --project tools/BalanceRunner -- [--years 1000] [--seed 1] [--strategy idle|scripted] [--out balance.csv]
//   dotnet run --project tools/BalanceRunner -- --pacing 1 [--seeds 5] [--years 3000] [--speeds max,1,10]
//     (real-time pacing per speed: see PacingReport.cs)

using System.Globalization;
using System.Text;
using DivineRealm.Data;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Ai;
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

if (options.ContainsKey("npc"))
{
    NpcReport.Run(data, int.Parse(options.GetValueOrDefault("seeds", "4")), int.Parse(options.GetValueOrDefault("years", "600")));
    return;
}

if (options.ContainsKey("pacing"))
{
    int[] speeds = options.GetValueOrDefault("speeds", "max,1,10").Split(',').Select(s => s == "max" ? 0 : int.Parse(s)).ToArray();
    PacingReport.Run(data, int.Parse(options.GetValueOrDefault("seeds", "5")), int.Parse(options.GetValueOrDefault("years", "3000")), speeds);
    return; // C# vs Python: `return` in top-level code ends the program, like sys.exit(0)
}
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
/// A simple, sensible god with no army: the same GodAi the NPC gods use (see
/// src/DivineRealm.Sim/Ai/GodAi.cs), with its war budget at zero.
/// </summary>
sealed class ScriptedStrategy : IStrategy
{
    private readonly GodAi _ai = new(militaryShare: 0);
    public void Act(Realm realm, GameData data) => _ai.Act(realm, data);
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
