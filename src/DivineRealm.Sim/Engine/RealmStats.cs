using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>Derived numbers for the faith economy and military, shared by the tick engine and UIs.</summary>
public static class RealmStats
{
    /// <summary>
    /// Coins per real day at x1 speed (before any share for faster time):
    /// sum over settlements of population × faith per person (by stage) × stability factor × faith bonuses.
    /// </summary>
    public static double FaithPerDay(Realm realm, GameData data, Dictionary<string, Modifiers>? mods = null)
    {
        // `??=` assigns only if the left side is null, like `mods = mods or compute()`.
        mods ??= ModifierCalculator.Compute(realm, data);

        double total = 0;
        foreach (Settlement s in realm.Settlements)
            total += SettlementFaithPerDay(s, data, mods[s.RegionId]);
        return total;
    }

    public static double SettlementFaithPerDay(Settlement s, GameData data, Modifiers mods) =>
        s.Population
        * data.Stage(s.Stage).FaithPerCapitaPerDay
        * (0.5 + 0.5 * s.Stability) // unhappy believers pray half-heartedly
        * mods.Multiplier(EffectType.FaithPct)
        * data.Balance.TicksPerRealDay / Realm.FaithSeasonsPerDay; // stage faith is per 24 seasons; a real day may hold more

    /// <summary>
    /// What blessing a settlement into a stage costs: the stage's listed price, or
    /// <see cref="StageDef.BlessingFaithDays"/> days of that settlement's own faith (at x1),
    /// whichever is larger. So a big, devout town costs more to bless than a small one, and
    /// each age takes about the same real time however large the realm has grown.
    /// </summary>
    public static long BlessingCost(Realm realm, GameData data, Settlement s, CivStage stage)
    {
        StageDef def = data.Stage(stage);
        if (def.BlessingFaithDays <= 0) return def.AscensionCost;
        var mods = ModifierCalculator.Compute(realm, data); // per-region modifiers
        double faithDays = def.BlessingFaithDays * SettlementFaithPerDay(s, data, mods[s.RegionId]);
        return Math.Max(def.AscensionCost, (long)Math.Round(faithDays));
    }

    /// <summary>The blessing price for menus: "free" or "1,234 coins".</summary>
    public static string BlessingCostText(Realm realm, GameData data, Settlement s, CivStage stage)
    {
        long cost = BlessingCost(realm, data, s, stage);
        return cost == 0 ? "free" : $"{cost:N0} coins";
    }

    /// <summary>
    /// The share of faith (0..1) that keeps the realm's current speed running. Zero at x1,
    /// and zero during the free fast start: a realm with no blessed settlement yet, at or
    /// below the free start speed.
    /// </summary>
    public static double SpeedFaithShare(Realm realm, GameData data)
    {
        if (realm.SpeedMultiplier <= 1 || InFreeStart(realm, data)) return 0;
        return data.Balance.SpeedOptions.FirstOrDefault(o => o.Multiplier == realm.SpeedMultiplier)?.FaithShare ?? 0;
    }

    /// <summary>Whether the realm's speed is free because no settlement has been blessed yet.</summary>
    public static bool InFreeStart(Realm realm, GameData data) =>
        realm.HighestStage == CivStage.Barbarian && realm.SpeedMultiplier <= data.Balance.FreeStartSpeed;

    /// <summary>Coins that actually reach the god per real day: faith × speed, minus the speed's share.</summary>
    public static double CoinsPerRealDay(Realm realm, GameData data) =>
        FaithPerDay(realm, data) * Math.Max(1, realm.SpeedMultiplier) * (1 - SpeedFaithShare(realm, data));

    /// <summary>Power = count × tier multiplier × gear multiplier × formation multiplier.</summary>
    public static double UnitPower(ArmyUnit unit, GameData data)
    {
        List<double> tiers = data.Balance.TierPowerMultipliers;
        double tier = tiers[Math.Clamp(unit.Tier - 1, 0, tiers.Count - 1)];
        double gear = unit.GearId is not null && data.GearById.TryGetValue(unit.GearId, out GearDef? g) ? g.PowerMultiplier : 1;
        double formation = data.FormationsById.TryGetValue(unit.FormationId, out FormationDef? f) ? f.PowerMultiplier : 1;
        return unit.Count * tier * gear * formation;
    }

    public static double ArmyPower(Realm realm, GameData data) => realm.Army.Sum(u => UnitPower(u, data));

    /// <summary>Defense multiplier in a region from walls (and later terrain): +25% → 1.25.</summary>
    public static double DefenseMultiplier(Realm realm, GameData data, string regionId) =>
        ModifierCalculator.Compute(realm, data)[regionId].Multiplier(EffectType.DefensePct);
}
