using DivineRealm.Sim.Combat;
using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Time;

namespace DivineRealm.Sim.Ai;

/// <summary>
/// NPC gods: realms played by <see cref="GodAi"/>. They live and grow under the same rules
/// as players' realms, raid players once both are old enough, and can be raided and
/// conquered. The server keeps a shared pool of them; these are the rules, on plain objects.
/// </summary>
public static class NpcGods
{
    /// <summary>Creates a newborn NPC god with a random temperament.</summary>
    public static Realm Create(GameData data, ulong seed, DateTimeOffset nowUtc)
    {
        NpcGodsDef npc = data.Balance.NpcGods;
        var rng = new Pcg32(seed, stream: 77); // its own stream: the realm itself uses the default
        string name = NameGenerator.Word(rng);
        Realm realm = RealmGenerator.Generate(data, seed, name, nowUtc);
        realm.Npc = new NpcProfile
        {
            Title = npc.Titles[rng.NextInt(npc.Titles.Count)],
            SpeedCap = npc.SpeedCaps[rng.NextInt(npc.SpeedCaps.Count)],
            MilitaryShare = npc.MilitaryShareMin + rng.NextDouble() * (npc.MilitaryShareMax - npc.MilitaryShareMin),
            Aggression = 0.4 + rng.NextDouble() * 0.6,
        };
        realm.SpeedMultiplier = TimeController.FastestUnlocked(realm, data);
        return realm;
    }

    /// <summary>"Vashkor the Iron".</summary>
    public static string FullName(Realm npc) => npc.Npc is null ? npc.Name : $"{npc.Name} {npc.Npc.Title}";

    /// <summary>
    /// Brings an NPC realm up to now, letting its god act every realm year and keeping its
    /// speed at the fastest it has unlocked (up to its cap).
    /// </summary>
    public static CatchUpResult Advance(Realm npc, GameData data, DateTimeOffset nowUtc)
    {
        NpcProfile profile = npc.Npc ?? throw new ArgumentException("Not an NPC realm.", nameof(npc));
        var ai = new GodAi(profile.MilitaryShare);
        void PickSpeed(Realm r) => r.SpeedMultiplier = data.Balance.SpeedOptions
            .Where(o => o.Multiplier <= profile.SpeedCap && TimeController.IsUnlocked(r, data, o)).Max(o => o.Multiplier);

        Regroup(npc); // any raiding party left over from a battle comes home first
        PickSpeed(npc);
        return TimeController.CatchUp(npc, data, nowUtc, r => { ai.Act(r, data); PickSpeed(r); });
    }

    /// <summary>Attack power of the realm's whole army (what it could send on a raid).</summary>
    public static double AttackPower(Realm realm, GameData data) =>
        realm.Army.Where(u => u.Count > 0).Sum(u => RealmStats.UnitPower(u, data));

    /// <summary>
    /// Splits off a raiding party worth about <paramref name="targetPower"/> (the same share
    /// of every unit, rounded up), or the whole army if it is weaker. Returns the ids to send.
    /// </summary>
    public static List<string> FormRaidParty(Realm npc, GameData data, double targetPower)
    {
        double total = AttackPower(npc, data);
        if (total <= 0) return [];
        double share = Math.Min(1, targetPower / total);
        List<string> ids = [];
        foreach (ArmyUnit unit in npc.Army.Where(u => u.Count > 0).OrderBy(u => u.Id, StringComparer.Ordinal).ToList())
        {
            int count = Math.Min(unit.Count, (int)Math.Ceiling(unit.Count * share));
            if (count == unit.Count) { ids.Add(unit.Id); continue; }
            var party = new ArmyUnit
            {
                Id = npc.NewId("u"),
                Name = $"{unit.Name} (raiders)",
                RegionId = unit.RegionId,
                Count = count,
                Tier = unit.Tier,
                GearId = unit.GearId,
                FormationId = unit.FormationId,
                HomeSettlementId = null, // not fed or recruited into while away
                DetachedFromId = unit.Id,
            };
            unit.Count -= count;
            npc.Army.Add(party);
            ids.Add(party.Id);
        }
        return ids;
    }

    /// <summary>Raiding parties rejoin the units they came from.</summary>
    public static void Regroup(Realm realm)
    {
        foreach (ArmyUnit party in realm.Army.Where(u => u.DetachedFromId is not null).ToList())
        {
            ArmyUnit? home = realm.FindUnit(party.DetachedFromId!);
            if (home is not null) home.Count += party.Count;
            realm.Army.Remove(party);
        }
    }

    /// <summary>
    /// The chance that some rival raids a player during <paramref name="realmYears"/> of the
    /// player's realm time, given the rival's aggression.
    /// </summary>
    public static double RaidChance(GameData data, double realmYears, double aggression) =>
        1 - Math.Pow(1 - data.Balance.NpcGods.RaidChancePerYear * aggression, Math.Max(0, realmYears));

    /// <summary>
    /// Picks which NPC raids a player whose main region defends with <paramref name="defence"/>:
    /// one strong enough to send at least RaidPowerMin of it, preferring those closest to the
    /// player's strength (so a newcomer isn't flattened by an ancient empire). Returns an index
    /// into <paramref name="attackPowers"/>, or null if no rival is strong enough.
    /// </summary>
    public static int? ChooseRaider(IReadOnlyList<double> attackPowers, double defence, GameData data, Pcg32 rng)
    {
        NpcGodsDef npc = data.Balance.NpcGods;
        List<int> able = Enumerable.Range(0, attackPowers.Count).Where(i => attackPowers[i] >= defence * npc.RaidPowerMin).ToList();
        if (able.Count == 0) return null;
        // Weight 1 / (1 + |log(power ÷ defence)|): a rival of equal strength is the likeliest.
        double[] weights = able.Select(i => 1 / (1 + Math.Abs(Math.Log(attackPowers[i] / Math.Max(1, defence))))).ToArray();
        double roll = rng.NextDouble() * weights.Sum();
        for (int k = 0; k < able.Count; k++)
        {
            roll -= weights[k];
            if (roll <= 0) return able[k];
        }
        return able[^1];
    }

    /// <summary>
    /// An NPC raids a player: forms a party sized to the player's defence, fights, and
    /// regroups. Returns the result (with the NPC's report), or a failure if it couldn't.
    /// </summary>
    public static AttackResult Raid(Realm npc, Realm player, GameData data, ulong seed, DateTimeOffset nowUtc)
    {
        NpcGodsDef def = data.Balance.NpcGods;
        string? region = BattleSystem.MainRegion(player);
        if (region is null) return AttackResult.Fail($"{player.Name} has no settlements.");
        double defence = BattleSystem.DefencePower(player, data, region);
        var rng = new Pcg32(seed, stream: 91);
        double target = defence * (def.RaidPowerMin + rng.NextDouble() * (def.RaidPowerMax - def.RaidPowerMin));

        List<string> party = FormRaidParty(npc, data, target);
        AttackResult result = BattleSystem.Attack(npc, party, player, region, data, seed, nowUtc, defenderCanFall: false);
        Regroup(npc);
        return result;
    }
}
