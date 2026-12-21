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
    public static List<ChronicleEntry> Advance(Realm realm, GameData data, long ticks)
    {
        var entries = new List<ChronicleEntry>();
        for (long i = 0; i < ticks; i++)
            entries.AddRange(Step(realm, data));
        return entries;
    }

    /// <summary>Runs exactly one season.</summary>
    public static List<ChronicleEntry> Step(Realm realm, GameData data)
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
        CollectFaith(ctx);

        realm.Tick++;
        realm.RngState = rng.GetState(); // save the RNG position for next time
        return ctx.NewEntries;
    }

    /// <summary>
    /// One tick is one real hour at x1, so each tick pays 1/24 of the daily faith.
    /// Fractions of a coin carry over in CoinFraction so nothing is lost to rounding.
    /// </summary>
    private static void CollectFaith(TickContext ctx)
    {
        Realm realm = ctx.Realm;
        double perDay = RealmStats.FaithPerDay(realm, ctx.Data, ctx.Mods);

        realm.CoinFraction += perDay / Realm.TicksPerRealDay;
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
