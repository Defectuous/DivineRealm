using DivineRealm.Data;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Time;

namespace DivineRealm.Sim.Tests.Time;

public class TimeControllerTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static Realm NewRealm() => RealmGenerator.Generate(Data, 31, "Time", Start);

    [Fact]
    public void OneRealDayIsSixRealmYearsAtX1()
    {
        Realm realm = NewRealm();

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddDays(1));

        Assert.Equal(24, result.Ticks);
        Assert.Equal(6 * Realm.TicksPerYear, realm.Tick);
        Assert.Equal(Start.AddDays(1), realm.LastSimulatedUtc);
    }

    [Fact]
    public void PartialHoursCarryOver()
    {
        Realm realm = NewRealm();

        // 40 minutes: not a whole season yet.
        Assert.Equal(0, TimeController.CatchUp(realm, Data, Start.AddMinutes(40)).Ticks);
        // 40 more minutes: 80 minutes in total, so one season has passed.
        Assert.Equal(1, TimeController.CatchUp(realm, Data, Start.AddMinutes(80)).Ticks);
        Assert.Equal(1, realm.Tick);
    }

    [Fact]
    public void FasterSpeedRunsMoreSeasonsAndCosts()
    {
        Realm realm = NewRealm();
        realm.Coins = 1_000;
        realm.SpeedMultiplier = 2;
        long costPerDay = Data.Balance.SpeedOptions.First(o => o.Multiplier == 2).CostPerDay;

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddHours(12));

        Assert.Equal(24, result.Ticks);           // 12 hours × 2
        Assert.Equal((long)Math.Ceiling(costPerDay / 2.0), result.SpeedCost); // half a day's cost, rounded up
        Assert.False(result.SpeedDropped);
    }

    [Fact]
    public void RunningOutOfCoinsDropsToX1()
    {
        Realm realm = NewRealm();
        long costPerDay = Data.Balance.SpeedOptions.First(o => o.Multiplier == 10).CostPerDay;
        realm.Coins = costPerDay / 4; // enough for 6 hours at x10
        realm.SpeedMultiplier = 10;

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddHours(10));

        Assert.True(result.SpeedDropped);
        Assert.Equal(1, realm.SpeedMultiplier);
        Assert.Equal(6 * 10 + 4, result.Ticks); // 6 hours fast, then 4 hours at x1
    }

    [Fact]
    public void OfflineTimeIsCapped()
    {
        Realm realm = NewRealm();

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddDays(365));

        Assert.True(result.Capped);
        Assert.Equal((long)(Data.Balance.MaxOfflineDays * 24), result.Ticks);
    }

    [Fact]
    public void ClockGoingBackwardsDoesNothing()
    {
        Realm realm = NewRealm();
        Assert.Equal(0, TimeController.CatchUp(realm, Data, Start.AddHours(-5)).Ticks);
        Assert.Equal(0, realm.Tick);
    }
}
