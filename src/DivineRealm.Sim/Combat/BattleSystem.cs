using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Combat;

/// <summary>The result of an attack: whether it could happen, and if so the attacker's report.</summary>
public sealed record AttackResult(bool Success, string Message, BattleReport? Report)
{
    public static AttackResult Fail(string message) => new(false, message, null);
}

/// <summary>
/// Battles between two realms, Clash-of-Clans style: the attacker sends some army units
/// against one region of the defender, who fights with what is there (plus reinforcements
/// and a militia of believers). One seeded dice roll nudges the power ratio, and the
/// outcome table in balance.json ("combat") decides losses, loot and damage.
///
/// Pure rules on two realm objects: the server loads both, calls <see cref="Attack"/>, and
/// saves both. The same seed always gives the same battle.
/// </summary>
public static class BattleSystem
{
    /// <summary>
    /// The defence a region would put up now: units stationed there at full power, units
    /// elsewhere at the reinforcement share, plus a militia of its believers, all times the
    /// region's defence multiplier (walls, hills, mountains).
    /// </summary>
    public static double DefencePower(Realm defender, GameData data, string regionId)
    {
        CombatDef c = data.Balance.Combat;
        double army = defender.Army.Sum(u =>
            RealmStats.UnitPower(u, data) * (u.RegionId == regionId ? 1 : c.ReinforcementShare));
        double militia = defender.Settlements.Where(s => s.RegionId == regionId).Sum(s => s.Population) * c.MilitiaPowerPerCapita;
        return (army + militia) * RealmStats.DefenseMultiplier(defender, data, regionId);
    }

    /// <summary>The region an attacker strikes by default: the one with the most believers.</summary>
    public static string? MainRegion(Realm realm) =>
        realm.Settlements.GroupBy(s => s.RegionId)
            .OrderByDescending(g => g.Sum(s => s.Population)).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key).FirstOrDefault();

    /// <summary>Whether a realm is old enough to fight (the newcomer shield).</summary>
    public static bool CanFight(Realm realm, GameData data) => realm.HighestStage >= data.Balance.Combat.RaidableFromStage;

    public static int Soldiers(Realm realm) => realm.Army.Sum(u => u.Count);

    /// <summary>
    /// <paramref name="attacker"/> sends <paramref name="unitIds"/> against
    /// <paramref name="regionId"/> of <paramref name="defender"/> (null = its main region).
    /// Applies losses, loot and damage to both realms, adds a report to each, and returns
    /// the attacker's report. If <paramref name="defenderCanFall"/> (NPC worlds) and the
    /// defender is broken, its world falls and the attacker takes the spoils; the caller
    /// then replaces the fallen world.
    /// </summary>
    public static AttackResult Attack(Realm attacker, IReadOnlyCollection<string> unitIds, Realm defender, string? regionId,
        GameData data, ulong seed, DateTimeOffset nowUtc, bool defenderCanFall)
    {
        CombatDef c = data.Balance.Combat;
        if (attacker.Id == defender.Id) return AttackResult.Fail("A god can't attack its own realm.");
        if (!CanFight(attacker, data))
            return AttackResult.Fail($"Your believers must reach the {data.Stage(c.RaidableFromStage).Name} age before they can go to war.");
        if (!CanFight(defender, data))
            return AttackResult.Fail($"{defender.Name} is still young (below the {data.Stage(c.RaidableFromStage).Name} age) and protected by the gods.");

        List<ArmyUnit> sent = [];
        foreach (string id in unitIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ArmyUnit? unit = attacker.FindUnit(id);
            if (unit is null) return AttackResult.Fail($"You have no army unit '{id}'.");
            if (unit.Count > 0) sent.Add(unit);
        }
        if (sent.Count == 0) return AttackResult.Fail("Choose at least one army unit with soldiers in it.");

        regionId ??= MainRegion(defender);
        Region? region = regionId is null ? null : defender.FindRegion(regionId);
        if (region is null) return AttackResult.Fail($"{defender.Name} has no region to attack.");

        // ---- The roll ----
        double attack = sent.Sum(u => RealmStats.UnitPower(u, data));
        double defence = Math.Max(1, DefencePower(defender, data, region.Id)); // never divide by zero
        var rng = new Pcg32(seed);
        double spread = Math.Log(1 + c.DiceSpread);
        double luck = Math.Exp((rng.NextDouble() * 2 - 1) * spread); // even on a log scale: x1.3 as likely as ÷1.3
        double ratio = attack / defence * luck;
        BattleOutcomeDef outcome = c.Outcomes.OrderByDescending(o => o.MinRatio).First(o => ratio >= o.MinRatio);

        // ---- Soldiers lost ----
        int attackerLost = 0;
        foreach (ArmyUnit u in sent) attackerLost += Lose(u, outcome.AttackerLossPct / 100);
        int defenderLost = 0;
        foreach (ArmyUnit u in defender.Army.OrderBy(u => u.Id, StringComparer.Ordinal))
            defenderLost += Lose(u, outcome.DefenderLossPct / 100 * (u.RegionId == region.Id ? 1 : c.ReinforcementShare));

        // ---- If the attacker won: loot, the dead, ruins ----
        long coinsLooted = 0, killed = 0;
        Dictionary<string, long> resources = [];
        List<string> ruins = [];
        if (outcome.AttackerWins)
        {
            double share = outcome.LootPct / 100;
            coinsLooted = (long)Math.Floor(defender.Coins * share);
            defender.Coins -= coinsLooted;
            attacker.Coins += coinsLooted;
            // Dictionary order isn't fixed: sort the keys so the battle is the same everywhere.
            foreach (string res in defender.Inventory.Resources.Keys.Order(StringComparer.Ordinal).ToList())
            {
                long amount = (long)Math.Floor(defender.Inventory.ResourceAmount(res) * share);
                if (amount <= 0) continue;
                defender.Inventory.TryRemoveResource(res, amount);
                attacker.Inventory.AddResource(res, amount);
                resources[res] = amount;
            }

            double popShare = outcome.PopulationLossPct / 100;
            foreach (Settlement s in defender.Settlements.Where(s => s.RegionId == region.Id))
            {
                double dead = s.Population * popShare;
                s.Population -= dead;
                killed += (long)Math.Round(dead);
            }

            foreach (PlacedBuilding b in defender.Buildings.Where(b => b.RegionId == region.Id).OrderBy(b => b.Id, StringComparer.Ordinal).ToList())
                if (rng.Chance(outcome.BuildingLossChance))
                {
                    defender.Buildings.Remove(b);
                    ruins.Add(data.BuildingsById.TryGetValue(b.BuildingId, out BuildingDef? def) ? def.Name : b.BuildingId);
                }
        }

        // ---- A broken world falls ----
        bool fell = defenderCanFall && outcome.AttackerWins
            && Soldiers(defender) < c.FallWhenDefendersBelowShare * sent.Sum(u => u.Count);
        long spoilsCoins = 0;
        Dictionary<string, int> spoilsCards = [];
        if (fell)
        {
            spoilsCoins = (long)Math.Floor(defender.Coins * c.FallenWorldCoinShare);
            defender.Coins -= spoilsCoins;
            attacker.Coins += spoilsCoins;
            foreach (string res in defender.Inventory.Resources.Keys.Order(StringComparer.Ordinal).ToList())
            {
                long amount = defender.Inventory.ResourceAmount(res);
                defender.Inventory.TryRemoveResource(res, amount);
                attacker.Inventory.AddResource(res, amount);
                resources[res] = resources.GetValueOrDefault(res) + amount;
            }
            foreach (string card in defender.Inventory.Cards.Keys.Order(StringComparer.Ordinal).ToList())
            {
                int count = defender.Inventory.CardCount(card);
                defender.Inventory.TryRemoveCards(card, count);
                attacker.Inventory.AddCards(card, count);
                spoilsCards[card] = count;
            }
        }

        // ---- Reports for both sides ----
        var report = new BattleReport
        {
            Id = $"{nowUtc.ToUnixTimeMilliseconds()}-{seed % 100000}",
            RealUtc = nowUtc,
            Tick = attacker.Tick,
            YouAttacked = true,
            AttackerRealmId = attacker.Id,
            AttackerName = attacker.Name,
            DefenderRealmId = defender.Id,
            DefenderName = defender.Name,
            RegionName = region.Name,
            AttackPower = Math.Round(attack, 1),
            DefencePower = Math.Round(defence, 1),
            Luck = Math.Round(luck, 3),
            Outcome = outcome.Name,
            AttackerWon = outcome.AttackerWins,
            AttackerSoldiersLost = attackerLost,
            DefenderSoldiersLost = defenderLost,
            CoinsLooted = coinsLooted,
            ResourcesLooted = resources,
            BelieversKilled = killed,
            BuildingsDestroyed = ruins,
            WorldFell = fell,
            SpoilsCoins = spoilsCoins,
            SpoilsCards = spoilsCards,
        };
        AddReport(attacker, report, data);
        AddReport(defender, report with { YouAttacked = false, Tick = defender.Tick }, data);
        attacker.AddChronicle(Summary(report with { YouAttacked = true }), data.Balance.ChronicleLength);
        defender.AddChronicle(Summary(report with { YouAttacked = false }), data.Balance.ChronicleLength);

        return new AttackResult(true, Summary(report), report);
    }

    /// <summary>A one-line summary of a battle from the report holder's side.</summary>
    public static string Summary(BattleReport r)
    {
        string loot = r.CoinsLooted + r.SpoilsCoins > 0 ? $", {r.CoinsLooted + r.SpoilsCoins:N0} coins carried off" : "";
        string dead = r.BelieversKilled > 0 ? $", {r.BelieversKilled:N0} believers slain" : "";
        string ruins = r.BuildingsDestroyed.Count > 0 ? $", {string.Join(", ", r.BuildingsDestroyed)} destroyed" : "";
        string fell = r.WorldFell ? $" The world of {r.DefenderName} has FALLEN." : "";
        return r.YouAttacked
            ? $"⚔ You attacked {r.DefenderName} at {r.RegionName}: {r.Outcome}! You lost {r.AttackerSoldiersLost:N0} soldiers, "
              + $"they lost {r.DefenderSoldiersLost:N0}{loot}{dead}{ruins}.{fell}"
            : $"⚔ {r.AttackerName} raided {r.RegionName}: {(r.AttackerWon ? $"they won ({r.Outcome})" : $"you held ({r.Outcome})")}. "
              + $"You lost {r.DefenderSoldiersLost:N0} soldiers, they lost {r.AttackerSoldiersLost:N0}{loot}{dead}{ruins}.";
    }

    /// <summary>Kills a share of a unit (rounded to whole soldiers) and returns how many died.</summary>
    private static int Lose(ArmyUnit unit, double share)
    {
        int lost = Math.Min(unit.Count, (int)Math.Round(unit.Count * share));
        unit.Count -= lost;
        return lost;
    }

    private static void AddReport(Realm realm, BattleReport report, GameData data)
    {
        realm.BattleReports.Add(report);
        int extra = realm.BattleReports.Count - data.Balance.Combat.ReportsKept;
        if (extra > 0) realm.BattleReports.RemoveRange(0, extra);
    }
}
