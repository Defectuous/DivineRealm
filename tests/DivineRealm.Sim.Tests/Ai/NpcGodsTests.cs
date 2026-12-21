using DivineRealm.Data;
using DivineRealm.Sim.Ai;
using DivineRealm.Sim.Combat;
using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

namespace DivineRealm.Sim.Tests.Ai;

public class NpcGodsTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnNpcGodHasAProfileAndIsTheSameForTheSameSeed()
    {
        Realm a = NpcGods.Create(Data, 5, Start), b = NpcGods.Create(Data, 5, Start);

        Assert.NotNull(a.Npc);
        Assert.Equal(NpcGods.FullName(a), NpcGods.FullName(b));
        Assert.Equal(a.Npc!.SpeedCap, b.Npc!.SpeedCap);
        Assert.Contains(a.Npc.SpeedCap, Data.Balance.NpcGods.SpeedCaps);
        // The profile is saved with the realm.
        Assert.Equal(a.Npc.Title, RealmSerializer.FromJson(RealmSerializer.ToJson(a)).Npc!.Title);
    }

    [Fact]
    public void AnNpcGodPlaysItsRealmWhileTimePasses()
    {
        Realm npc = NpcGods.Create(Data, 5, Start);

        NpcGods.Advance(npc, Data, Start.AddDays(4));

        Assert.True(npc.Tick > 0);
        Assert.True(npc.HighestStage > CivStage.Barbarian, "it should bless its first town");
        Assert.NotEmpty(npc.Buildings); // it buys and places cards like a player
        Assert.True(npc.SpeedMultiplier <= npc.Npc!.SpeedCap);
    }

    [Fact]
    public void ARaidPartySplitsOffAndComesHomeWhole()
    {
        Realm npc = NpcGods.Create(Data, 5, Start);
        npc.Army.Add(new ArmyUnit { Id = "u9", Name = "Host", RegionId = npc.Regions[0].Id, Count = 1_000 });
        double full = NpcGods.AttackPower(npc, Data);

        List<string> party = NpcGods.FormRaidParty(npc, Data, full / 4);

        ArmyUnit raiders = npc.FindUnit(Assert.Single(party))!;
        Assert.Equal(250, raiders.Count);
        Assert.Equal(750, npc.FindUnit("u9")!.Count);

        NpcGods.Regroup(npc);
        Assert.Equal(1_000, Assert.Single(npc.Army).Count);
    }

    [Fact]
    public void RaidersAreMatchedToThePlayersStrength()
    {
        double[] powers = [10, 50, 1_000, 100_000];

        // Too weak for everyone: nobody raids a realm defending with 1,000,000.
        Assert.Null(NpcGods.ChooseRaider(powers, 1_000_000, Data, new Pcg32(1)));
        // Against a defence of 100, only rivals sending at least 60 qualify, and the one
        // of equal-ish strength (1,000) is chosen far more often than the giant.
        var rng = new Pcg32(2);
        int[] picks = new int[powers.Length];
        for (int i = 0; i < 2_000; i++) picks[NpcGods.ChooseRaider(powers, 100, Data, rng)!.Value]++;
        Assert.Equal(0, picks[0] + picks[1]);
        Assert.True(picks[2] > picks[3]);
    }

    [Fact]
    public void AnNpcRaidIsSizedToThePlayersDefence()
    {
        Realm npc = NpcGods.Create(Data, 5, Start);
        npc.Settlements[0].Stage = CivStage.Mortal;
        npc.Army.Add(new ArmyUnit { Id = "u9", Name = "Host", RegionId = npc.Regions[0].Id, Count = 100_000 });
        Realm player = RealmGenerator.Generate(Data, 8, "Player", Start);
        player.Settlements[0].Stage = CivStage.Mortal;
        double defence = BattleSystem.DefencePower(player, Data, BattleSystem.MainRegion(player)!);

        AttackResult result = NpcGods.Raid(npc, player, Data, 42, Start);

        Assert.True(result.Success, result.Message);
        double ratio = result.Report!.AttackPower / result.Report.DefencePower;
        Assert.InRange(ratio, Data.Balance.NpcGods.RaidPowerMin * 0.99, Data.Balance.NpcGods.RaidPowerMax * 1.1);
        Assert.Single(player.BattleReports);
        Assert.DoesNotContain(npc.Army, u => u.DetachedFromId is not null); // the party went home
    }
}
