using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Time;

/// <summary>
/// How long the game takes in REAL time at each speed: plays the scripted god on several
/// seeds per speed, and records when each milestone (blessing, Demigod) is reached, in
/// realm years and in real hours (a season lasts seasonRealMinutes ÷ speed).
///
/// Usage: dotnet run --project tools/BalanceRunner -- --pacing 1 [--seeds 5] [--years 3000] [--speeds max,1,10]
/// Speed 0 ("max") is a dedicated player: always the fastest speed unlocked. A fixed speed
/// is used once unlocked (slower until then).
/// </summary>
static class PacingReport
{
    private static readonly CivStage[] Milestones =
        [CivStage.Ancient, CivStage.Mortal, CivStage.Tier1, CivStage.Tier2, CivStage.Tier3, CivStage.Tier4, CivStage.Tier5,
         CivStage.Tier6, CivStage.Tier7, CivStage.Tier8, CivStage.Tier9, CivStage.Tier10];

    public static void Run(GameData data, int seeds, int maxYears, int[] speeds)
    {
        BalanceDef bal = data.Balance;
        Console.WriteLine($"Season = {bal.SeasonRealMinutes} real minutes at x1. Free start: x{bal.FreeStartSpeed} until the first blessing.");
        Console.WriteLine($"Scripted god, {seeds} seeds, up to {maxYears:N0} realm years. Times are medians across seeds.\n");

        foreach (int speed in speeds)
        {
            var results = Enumerable.Range(1, seeds).Select(s => Play(data, (ulong)s, maxYears, speed)).ToList();
            Console.WriteLine(speed == 0
                ? "=== Dedicated player: always the fastest unlocked speed"
                : $"=== Chosen speed x{speed} once unlocked (x{bal.FreeStartSpeed} free start; share of faith {bal.SpeedOptions.First(o => o.Multiplier == speed).FaithShare:P0})");
            Console.WriteLine($"  {"milestone",-10} {"reached",8} {"realm yr",9} {"real time",12} {"coins then",14} {"coins/day",15} {"towns",6}");
            foreach (string name in Milestones.Select(m => data.Stage(m).Name).Append("Demigod"))
            {
                var hits = results.Select(r => r.Hits.GetValueOrDefault(name)).Where(h => h is not null).Select(h => h!).ToList();
                if (hits.Count == 0) { Console.WriteLine($"  {name,-10} {"0/" + seeds,8}"); continue; }
                Console.WriteLine($"  {name,-10} {hits.Count + "/" + seeds,8} {Median(hits.Select(h => (double)h.Year)),9:N0} " +
                                  $"{Hours(Median(hits.Select(h => h.RealHours))),12} {Median(hits.Select(h => (double)h.Coins)),14:N0} " +
                                  $"{Median(hits.Select(h => h.FaithPerDay)),15:N0} {Median(hits.Select(h => (double)h.Towns)),6:N0}");
            }
            Console.WriteLine($"  end: {Median(results.Select(r => (double)r.Years)),5:N0} years in {Hours(Median(results.Select(r => r.RealHours)))}, " +
                              $"coins unspent {Median(results.Select(r => (double)r.EndCoins)):N0}, faith spent on speed {Median(results.Select(r => r.SpeedFaith)):N0}\n");
        }
    }

    private sealed record Hit(long Year, double RealHours, long Coins, double FaithPerDay, int Towns);
    private sealed record Result(Dictionary<string, Hit> Hits, long Years, double RealHours, long EndCoins, double SpeedFaith);

    private static Result Play(GameData data, ulong seed, int maxYears, int speed)
    {
        Realm realm = RealmGenerator.Generate(data, seed, "Pacing", DateTimeOffset.UnixEpoch);
        realm.SpeedMultiplier = data.Balance.FreeStartSpeed; // the free start, as a player would use it
        var god = new ScriptedStrategy();
        var hits = new Dictionary<string, Hit>();
        var totals = new TickTotals();
        double realHours = 0;
        long year = 0;

        for (year = 1; year <= maxYears; year++)
        {
            god.Act(realm, data);
            // Blessings happen inside Act, so a new stage is reached NOW, before this year runs.
            foreach (CivStage m in Milestones)
                if (realm.HighestStage >= m && !hits.ContainsKey(data.Stage(m).Name))
                    hits[data.Stage(m).Name] = new Hit(year, realHours, realm.Coins, RealmStats.CoinsPerRealDay(realm, data), realm.Settlements.Count);
            // Once the free start is over: the chosen speed, or the fastest unlocked if slower than that.
            if (realm.HighestStage != CivStage.Barbarian)
            {
                int fastest = TimeController.FastestUnlocked(realm, data);
                realm.SpeedMultiplier = speed == 0 ? fastest : Math.Min(speed, fastest);
            }

            realHours += Realm.TicksPerYear * data.Balance.SeasonRealMinutes / realm.SpeedMultiplier / 60;
            TickEngine.Advance(realm, data, Realm.TicksPerYear, totals);
            if (realm.DemigodSinceTick is not null && !hits.ContainsKey("Demigod"))
                hits["Demigod"] = new Hit(year, realHours, realm.Coins, RealmStats.CoinsPerRealDay(realm, data), realm.Settlements.Count);
            if (realm.HighestStage >= CivStage.Tier10) break;
        }
        return new Result(hits, Math.Min(year, maxYears), realHours, realm.Coins, totals.FaithSpentOnSpeed);
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] v = values.OrderBy(x => x).ToArray();
        return v.Length == 0 ? 0 : v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }

    /// <summary>"45 min", "6.5 h", "3.2 days".</summary>
    private static string Hours(double h) =>
        h < 1 ? $"{h * 60:N0} min" : h < 48 ? $"{h:N1} h" : $"{h / 24:N1} days";
}
