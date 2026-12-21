using DivineRealm.Data;
using DivineRealm.Sim.Combat;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

namespace DivineRealm.Sim.Tests.Combat;

public class BattleSystemTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A Mortal-age realm (old enough to fight) with one army unit of the given size.</summary>
    private static Realm Warrior(ulong seed, string name, int soldiers)
    {
        Realm realm = RealmGenerator.Generate(Data, seed, name, Now);
        Settlement home = realm.Settlements[0];
        home.Stage = CivStage.Mortal;
        realm.Coins = 10_000;
        realm.Army.Add(new ArmyUnit { Id = "u1", Name = $"{name} Guard", RegionId = home.RegionId, Count = soldiers, HomeSettlementId = home.Id });
        return realm;
    }

    [Fact]
    public void AStrongAttackerWinsAndCarriesOffLoot()
    {
        Realm attacker = Warrior(1, "Ares", 5_000);
        Realm defender = Warrior(2, "Hestia", 50);
        defender.Inventory.AddResource("dew", 10);
        long defenderCoins = defender.Coins;

        AttackResult result = BattleSystem.Attack(attacker, ["u1"], defender, null, Data, 7, Now, defenderCanFall: false);

        Assert.True(result.Success, result.Message);
        BattleReport report = result.Report!;
        Assert.True(report.AttackerWon);
        Assert.True(report.CoinsLooted > 0);
        Assert.Equal(defenderCoins - report.CoinsLooted, defender.Coins);
        Assert.Equal(10_000 + report.CoinsLooted, attacker.Coins);
        Assert.True(report.DefenderSoldiersLost > 0);
        Assert.True(report.BelieversKilled > 0);
        Assert.False(report.WorldFell); // a player's realm never falls
        // Both sides keep a copy of the report.
        Assert.True(Assert.Single(attacker.BattleReports).YouAttacked);
        Assert.False(Assert.Single(defender.BattleReports).YouAttacked);
    }

    [Fact]
    public void AWeakAttackerIsRepelledAndTakesNothing()
    {
        Realm attacker = Warrior(1, "Ares", 10);
        Realm defender = Warrior(2, "Hestia", 5_000);

        BattleReport report = BattleSystem.Attack(attacker, ["u1"], defender, null, Data, 7, Now, false).Report!;

        Assert.False(report.AttackerWon);
        Assert.Equal(0, report.CoinsLooted);
        Assert.Equal(0, report.BelieversKilled);
        Assert.True(report.AttackerSoldiersLost > 0);
        Assert.Equal(10_000, defender.Coins);
    }

    [Fact]
    public void TheSameSeedGivesTheSameBattle()
    {
        BattleReport Fight()
        {
            Realm a = Warrior(1, "Ares", 300), d = Warrior(2, "Hestia", 250);
            return BattleSystem.Attack(a, ["u1"], d, null, Data, 99, Now, false).Report!;
        }
        BattleReport first = Fight(), second = Fight();

        Assert.Equal(first.Luck, second.Luck);
        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Equal(first.DefenderSoldiersLost, second.DefenderSoldiersLost);
        Assert.Equal(first.BuildingsDestroyed, second.BuildingsDestroyed);
    }

    [Fact]
    public void YoungRealmsAreShielded()
    {
        Realm attacker = Warrior(1, "Ares", 1_000);
        Realm defender = Warrior(2, "Hestia", 0);
        defender.Settlements[0].Stage = CivStage.Ancient; // below the raidable age

        AttackResult result = BattleSystem.Attack(attacker, ["u1"], defender, null, Data, 7, Now, false);

        Assert.False(result.Success);
        Assert.Empty(defender.BattleReports);
        Assert.Equal(1_000, attacker.Army[0].Count);
    }

    [Fact]
    public void ABrokenNpcWorldFallsAndTheWinnerTakesTheSpoils()
    {
        Realm attacker = Warrior(1, "Ares", 5_000);
        Realm npc = Warrior(2, "Old Kronos", 20);
        npc.Inventory.AddCards("shrine", 2);
        npc.Inventory.AddResource("dew", 4);

        BattleReport report = BattleSystem.Attack(attacker, ["u1"], npc, null, Data, 7, Now, defenderCanFall: true).Report!;

        Assert.True(report.WorldFell);
        Assert.True(report.SpoilsCoins > 0);
        Assert.Equal(2, attacker.Inventory.CardCount("shrine"));
        Assert.Equal(4, attacker.Inventory.ResourceAmount("dew"));
        Assert.Empty(npc.Inventory.Cards);
        Assert.Empty(npc.Inventory.Resources);
    }

    [Fact]
    public void ReportsSurviveSaveAndLoad()
    {
        Realm a = Warrior(1, "Ares", 300), d = Warrior(2, "Hestia", 100);
        BattleSystem.Attack(a, ["u1"], d, null, Data, 3, Now, false);

        Realm loaded = RealmSerializer.FromJson(RealmSerializer.ToJson(a));

        BattleReport report = Assert.Single(loaded.BattleReports);
        Assert.Equal("Hestia", report.DefenderName);
        Assert.Equal(a.BattleReports[0].Outcome, report.Outcome);
    }
}
