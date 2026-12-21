using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>
/// Advances a realm one season (tick) at a time. This is the heart of the simulation.
/// It's deterministic: the same realm + the same data always gives the same result,
/// because all randomness comes from the realm's own saved PCG32 state.
/// </summary>
public static class TickEngine
{
    /// <summary>Runs <paramref name="ticks"/> seasons. Returns the chronicle entries written along the way.</summary>
    /// <param name="totals">Optional: adds up things worth reporting, such as faith spent on speed.</param>
    public static List<ChronicleEntry> Advance(Realm realm, GameData data, long ticks, TickTotals? totals = null)
    {
        var entries = new List<ChronicleEntry>();
        for (long i = 0; i < ticks; i++)
            entries.AddRange(Step(realm, data, totals));
        return entries;
    }

    /// <summary>Runs exactly one season.</summary>
    public static List<ChronicleEntry> Step(Realm realm, GameData data, TickTotals? totals = null)
    {
        var rng = Pcg32.FromState(realm.RngState);

        // Commands that ran out stop applying before anything else happens.
        realm.ActiveCommands.RemoveAll(c => c.ExpiresAtTick <= realm.Tick);

        var ctx = new TickContext(realm, data, rng);

        // Order matters: nature first, then people eat what nature provides,
        // then the map changes, then income is counted on the final population.
        EcosystemSystem.Run(ctx);
        SettlementSystem.Run(ctx);
        EcosystemSystem.CheckExtinctions(ctx);
        ExpansionSystem.Run(ctx);
        ProductionSystem.Run(ctx);
        EventSystem.Run(ctx);
        CollectFaith(ctx, totals);

        realm.Tick++;
        realm.RngState = rng.GetState(); // save the RNG position for next time
        return ctx.NewEntries;
    }

    /// <summary>
    /// Each season pays its share of a real day's faith. At a faster speed, part of it
    /// goes to keeping time fast instead (see balance.json speedOptions).
    /// Fractions of a coin carry over in CoinFraction so nothing is lost to rounding.
    /// </summary>
    private static void CollectFaith(TickContext ctx, TickTotals? totals)
    {
        Realm realm = ctx.Realm;
        double perDay = RealmStats.FaithPerDay(realm, ctx.Data, ctx.Mods);
        double perSeason = perDay / ctx.Balance.TicksPerRealDay;
        double forSpeed = perSeason * RealmStats.SpeedFaithShare(realm, ctx.Data);
        if (totals is not null) totals.FaithSpentOnSpeed += forSpeed;

        realm.CoinFraction += perSeason - forSpeed;
        long whole = (long)Math.Floor(realm.CoinFraction);
        realm.Coins += whole;
        realm.CoinFraction -= whole;

        if (realm.DemigodSinceTick is null && perDay >= ctx.Balance.DemigodFaithPerDay)
        {
            realm.DemigodSinceTick = realm.Tick;
            ctx.Log($"Your believers' faith reached {perDay:N0} coins a day. You have ascended to DEMIGOD!");
        }
    }
}

/// <summary>Running totals over several ticks, for reports such as "faster time used 120 coins of faith".</summary>
public sealed class TickTotals
{
    public double FaithSpentOnSpeed { get; set; }
}
