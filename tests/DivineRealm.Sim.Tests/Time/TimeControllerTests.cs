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

    /// <summary>A realm at x1 (new realms start at the free fast-start speed).</summary>
    private static Realm NewRealm()
    {
        Realm realm = RealmGenerator.Generate(Data, 31, "Time", Start);
        realm.SpeedMultiplier = 1;
        return realm;
    }

    private static double SeasonMinutes => Data.Balance.SeasonRealMinutes;

    [Fact]
    public void OneRealDayRunsTheConfiguredSeasonsAtX1()
    {
        Realm realm = NewRealm();

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddDays(1));

        long perDay = (long)Data.Balance.TicksPerRealDay; // 96 with 15-minute seasons
        Assert.Equal(perDay, result.Ticks);
        Assert.Equal(perDay, realm.Tick);
        Assert.Equal(Start.AddDays(1), realm.LastSimulatedUtc);
    }

    [Fact]
    public void PartialSeasonsCarryOver()
    {
        Realm realm = NewRealm();

        // Two-thirds of a season: nothing yet.
        Assert.Equal(0, TimeController.CatchUp(realm, Data, Start.AddMinutes(SeasonMinutes * 2 / 3)).Ticks);
        // Another two-thirds: a season and a third in total, so one season has passed.
        Assert.Equal(1, TimeController.CatchUp(realm, Data, Start.AddMinutes(SeasonMinutes * 4 / 3)).Ticks);
        Assert.Equal(1, realm.Tick);
    }

    [Fact]
    public void FasterSpeedRunsMoreSeasonsAndUsesAShareOfFaith()
    {
        // Two copies of the same realm, one at x1 for 2 hours and one at x2 for 1 hour:
        // the same number of seasons, but the fast one keeps (1 - share) of its faith.
        Realm slow = NewRealm();
        Realm fast = NewRealm();
        fast.Settlements[0].Stage = CivStage.Ancient; // past the free start, so speed costs faith
        slow.Settlements[0].Stage = CivStage.Ancient;
        fast.SpeedMultiplier = 2;

        CatchUpResult slowResult = TimeController.CatchUp(slow, Data, Start.AddHours(2));
        CatchUpResult fastResult = TimeController.CatchUp(fast, Data, Start.AddHours(1));

        Assert.Equal(slowResult.Ticks, fastResult.Ticks);
        Assert.Equal(0, slowResult.SpeedCost);
        Assert.True(fastResult.SpeedCost > 0);

        double share = Data.Balance.SpeedOptions.First(o => o.Multiplier == 2).FaithShare;
        double slowEarned = slow.Coins + slow.CoinFraction, fastEarned = fast.Coins + fast.CoinFraction;
        double startCoins = Data.Balance.StartingCoins;
        Assert.Equal((slowEarned - startCoins) * (1 - share), fastEarned - startCoins, precision: 3);
        Assert.False(fastResult.SpeedDropped); // x2 is unlocked at Ancient
    }

    [Fact]
    public void FreeStartCostsNothingUntilTheFirstBlessing()
    {
        Realm realm = RealmGenerator.Generate(Data, 31, "Time", Start);
        Assert.Equal(Data.Balance.FreeStartSpeed, realm.SpeedMultiplier); // new realms start fast

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddHours(1));

        Assert.Equal((long)(60 / SeasonMinutes * Data.Balance.FreeStartSpeed), result.Ticks);
        Assert.Equal(0, result.SpeedCost);
    }

    [Fact]
    public void OfflineTimeIsCapped()
    {
        Realm realm = NewRealm();

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddDays(365));

        Assert.True(result.Capped);
        Assert.Equal((long)(Data.Balance.MaxOfflineDays * Data.Balance.TicksPerRealDay), result.Ticks);
    }

    [Fact]
    public void LongFastCatchUpsAreCappedInSeasons()
    {
        Realm realm = NewRealm();
        realm.Settlements[0].Stage = Data.Balance.SpeedOptions.First(o => o.Multiplier == 500).UnlockStage;
        realm.SpeedMultiplier = 500;

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddDays(3));

        Assert.True(result.Capped);
        Assert.Equal(Data.Balance.MaxCatchUpSeasons, result.Ticks);
        Assert.Equal(Start.AddDays(3), realm.LastSimulatedUtc); // the skipped time is gone, not owed
    }

    [Fact]
    public void ASpeedThatIsNotUnlockedIsSlowedBeforeCatchingUp()
    {
        Realm realm = NewRealm();
        realm.SpeedMultiplier = 500; // e.g. from an old save; a new realm hasn't unlocked it

        CatchUpResult result = TimeController.CatchUp(realm, Data, Start.AddHours(1));

        Assert.True(result.SpeedDropped);
        Assert.Equal(Data.Balance.FreeStartSpeed, realm.SpeedMultiplier); // the free start's speed
        Assert.Equal((long)(60 / SeasonMinutes * Data.Balance.FreeStartSpeed), result.Ticks);
    }

    [Fact]
    public void ClockGoingBackwardsDoesNothing()
    {
        Realm realm = NewRealm();
        Assert.Equal(0, TimeController.CatchUp(realm, Data, Start.AddHours(-5)).Ticks);
        Assert.Equal(0, realm.Tick);
    }
}
