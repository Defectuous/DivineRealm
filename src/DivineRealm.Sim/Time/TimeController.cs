using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Time;

/// <summary>What happened during a catch-up.</summary>
/// <param name="SpeedCost">Coins of faith that went to faster time instead of to the god.</param>
/// <param name="SpeedDropped">Always false now: speed is paid from faith and can't run out. Kept for older callers.</param>
/// <param name="Capped">The absence was longer than the catch-up limits, so some time was skipped.</param>
public sealed record CatchUpResult(
    long Ticks,
    TimeSpan RealTime,
    long SpeedCost,
    bool SpeedDropped,
    bool Capped,
    List<ChronicleEntry> Entries);

/// <summary>
/// Links realm time to real time. At x1 one season passes every
/// <see cref="BalanceDef.SeasonRealMinutes"/> real minutes (15 → 24 realm years per
/// real day); at xN, N times as often. When a realm is opened, every season since it
/// was last simulated is run ("offline catch-up").
/// </summary>
public static class TimeController
{
    /// <summary>
    /// Simulates every season owed between <see cref="Realm.LastSimulatedUtc"/> and
    /// <paramref name="nowUtc"/>, at the realm's speed. Faster speeds are paid as they run,
    /// with a share of each season's faith (see <see cref="RealmStats.SpeedFaithShare"/>).
    /// </summary>
    public static CatchUpResult CatchUp(Realm realm, GameData data, DateTimeOffset nowUtc)
    {
        if (nowUtc <= realm.LastSimulatedUtc)
            return new CatchUpResult(0, TimeSpan.Zero, 0, false, false, []);

        BalanceDef bal = data.Balance;
        TimeSpan elapsed = nowUtc - realm.LastSimulatedUtc;
        TimeSpan maxAbsence = TimeSpan.FromDays(bal.MaxOfflineDays);
        bool capped = elapsed > maxAbsence;
        if (capped) elapsed = maxAbsence; // very long absences only count up to the cap

        int speed = Math.Max(1, realm.SpeedMultiplier);
        double exactTicks = elapsed.TotalMinutes / bal.SeasonRealMinutes * speed;
        long ticks = (long)Math.Floor(exactTicks);

        // Fast speeds over long absences could mean millions of seasons: run at most the limit.
        if (ticks > bal.MaxCatchUpSeasons)
        {
            ticks = bal.MaxCatchUpSeasons;
            exactTicks = ticks;
            capped = true;
        }

        var totals = new TickTotals();
        List<ChronicleEntry> entries = TickEngine.Advance(realm, data, ticks, totals);

        // Keep the leftover fraction of a season for next time, so short, frequent
        // catch-ups lose no time. (When capped, the skipped time is simply gone.)
        double leftoverMinutes = (exactTicks - ticks) * bal.SeasonRealMinutes / speed;
        realm.LastSimulatedUtc = capped ? nowUtc : nowUtc - TimeSpan.FromMinutes(leftoverMinutes);

        return new CatchUpResult(ticks, elapsed, (long)Math.Round(totals.FaithSpentOnSpeed), false, capped, entries);
    }

    /// <summary>Realm years per real day at a speed.</summary>
    public static double YearsPerRealDay(GameData data, int multiplier) =>
        data.Balance.TicksPerRealDay * multiplier / Realm.TicksPerYear;

    /// <summary>What a speed costs this realm, for menus: "free", "free until your first blessing" or "40% of faith".</summary>
    public static string SpeedCostText(Realm realm, GameData data, SpeedOptionDef option)
    {
        if (option.Multiplier <= 1 || option.FaithShare <= 0) return "free";
        if (realm.HighestStage == CivStage.Barbarian && option.Multiplier <= data.Balance.FreeStartSpeed)
            return "free until your first blessing";
        return $"{option.FaithShare:P0} of faith";
    }

    /// <summary>Real time from one season to the next at the realm's current speed.</summary>
    public static TimeSpan SeasonLength(Realm realm, GameData data) =>
        TimeSpan.FromMinutes(data.Balance.SeasonRealMinutes / Math.Max(1, realm.SpeedMultiplier));
}
