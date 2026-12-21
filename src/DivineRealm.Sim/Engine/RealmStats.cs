using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>Derived numbers for the faith economy and military, shared by the tick engine and UIs.</summary>
public static class RealmStats
{
    /// <summary>
    /// Coins per real day at x1 speed:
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
        * mods.Multiplier(EffectType.FaithPct);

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
