using Realmforge.Sim.Time;

namespace Realmforge.Sim.Tests;

/// <summary>The realm calendar, the clock, and ad boosts.</summary>
public class TimeTests
{
    private static readonly DateTime Born = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static RealmState NewRealm() => RealmSim.Create("Test", 42, Born);

    // ---------------------------------------------------------------- Calendar

    [Fact]
    public void ANewRealmStartsOnTheFirstDayOfSpring()
    {
        Assert.Equal(new RealmDate(1, Season.Spring, 1, 0.0), Calendar.DateAt(0));
    }

    [Theory]
    [InlineData(1, 1, Season.Spring, 2)]
    [InlineData(89, 1, Season.Spring, 90)]
    [InlineData(90, 1, Season.Summer, 1)]
    [InlineData(359, 1, Season.Winter, 90)]
    [InlineData(360, 2, Season.Spring, 1)]
    public void DaysRollIntoSeasonsAndYears(long day, long year, Season season, int dayOfSeason)
    {
        RealmDate date = Calendar.DateAt(day * Calendar.MsPerDay);
        Assert.Equal((year, season, dayOfSeason), (date.Year, date.Season, date.DayOfSeason));
    }

    // ---------------------------------------------------------------- Clock

    [Fact]
    public void OneRealDayIsOneRealmYear()
    {
        RealmState realm = NewRealm();

        long days = RealmSim.AdvanceTo(realm, Born.AddDays(1));

        Assert.Equal(360, days);
        Assert.Equal(new RealmDate(2, Season.Spring, 1, 0.0), Calendar.DateAt(realm.RealmMs));
        Assert.Equal(8 * 360, realm.Faith); // 8 believers × 1 faith × 360 days
    }

    [Fact]
    public void ARealmDayLastsFourRealMinutes()
    {
        RealmState realm = NewRealm();

        Assert.Equal(0, RealmSim.AdvanceTo(realm, Born.AddMinutes(4).AddMilliseconds(-1)));
        Assert.Equal(1, RealmSim.AdvanceTo(realm, Born.AddMinutes(4)));
    }

    [Fact]
    public void ManySmallStepsEqualOneBigStep()
    {
        RealmState stepped = NewRealm(), once = NewRealm();

        // Uneven steps, with fractions of a millisecond, across a whole real day.
        DateTime t = Born;
        while (t < Born.AddDays(1))
        {
            t = t.AddTicks(7_777_777); // 0.7777777 s
            RealmSim.AdvanceTo(stepped, t);
        }
        RealmSim.AdvanceTo(once, t);

        Assert.Equal(once.RealmMs, stepped.RealmMs);
        Assert.Equal(once.Faith, stepped.Faith);
    }

    [Fact]
    public void GoingBackInTimeDoesNothing()
    {
        RealmState realm = NewRealm();
        RealmSim.AdvanceTo(realm, Born.AddHours(1));
        long before = realm.RealmMs;

        Assert.Equal(0, RealmSim.AdvanceTo(realm, Born.AddMinutes(30)));
        Assert.Equal(before, realm.RealmMs);
    }

    [Fact]
    public void NextDayEndsExactlyWhenTheDayFinishes()
    {
        RealmState realm = NewRealm();
        RealmSim.AdvanceTo(realm, Born.AddSeconds(100)); // part-way into day 1

        DateTime next = RealmSim.NextDayEndsUtc(realm);

        Assert.Equal(Born.AddMinutes(4), next);
        RealmState copy = NewRealm();
        RealmSim.AdvanceTo(copy, Born.AddSeconds(100));
        Assert.Equal(0, RealmSim.AdvanceTo(copy, next.AddMilliseconds(-1)));
        Assert.Equal(1, RealmSim.AdvanceTo(copy, next));
    }

    // ---------------------------------------------------------------- Boosts

    [Fact]
    public void ABoostRunsTimeTenTimesFasterForTwoHours()
    {
        RealmState realm = NewRealm();
        Assert.True(Boosts.TryStart(realm, Born));

        // 2 real hours at 10× = 20 hours at 1× = 300 realm days.
        Assert.Equal(300, RealmSim.AdvanceTo(realm, Born.AddHours(2)));
        Assert.Null(realm.BoostEndsUtc);
        // Afterwards, back to normal: 4 real minutes per day.
        Assert.Equal(1, RealmSim.AdvanceTo(realm, Born.AddHours(2).AddMinutes(4)));
    }

    [Fact]
    public void TheNextDayIsSoonerDuringABoost()
    {
        RealmState realm = NewRealm();
        Boosts.TryStart(realm, Born);

        Assert.Equal(Born.AddSeconds(24), RealmSim.NextDayEndsUtc(realm)); // 4 min / 10
    }

    [Fact]
    public void NextDayAccountsForABoostEndingMidDay()
    {
        RealmState realm = NewRealm();
        RealmSim.AdvanceTo(realm, Born.AddMinutes(2));   // half a day at 1×
        Boosts.TryStart(realm, realm.SimulatedToUtc);    // boost ends at Born + 2h 2min
        DateTime boostEnd = Born.AddHours(2).AddMinutes(2);
        // 6 s before the end: 300.25 days done, 0.75 of a day to go. The last 6 boosted
        // seconds cover 0.25; the remaining half day takes 2 minutes at 1×.
        RealmSim.AdvanceTo(realm, boostEnd.AddSeconds(-6));
        Assert.Equal(boostEnd.AddMinutes(2), RealmSim.NextDayEndsUtc(realm));
    }

    [Fact]
    public void StartingABoostDuringABoostAddsTwoHours()
    {
        RealmState realm = NewRealm();
        Boosts.TryStart(realm, Born);
        RealmSim.AdvanceTo(realm, Born.AddMinutes(30));

        Boosts.TryStart(realm, realm.SimulatedToUtc);

        Assert.Equal(Born.AddHours(4), realm.BoostEndsUtc);
    }

    [Fact]
    public void SixBoostsADayThenTheyResetAtMidnightUtc()
    {
        RealmState realm = NewRealm();
        for (int i = 0; i < Boosts.PerDay; i++) Assert.True(Boosts.TryStart(realm, Born));

        Assert.False(Boosts.TryStart(realm, Born));
        Assert.Equal(0, Boosts.LeftToday(realm, Born));

        DateTime tomorrow = Born.Date.AddDays(1);
        RealmSim.AdvanceTo(realm, tomorrow);
        Assert.Equal(Boosts.PerDay, Boosts.LeftToday(realm, tomorrow));
        Assert.True(Boosts.TryStart(realm, tomorrow));
    }

    [Fact]
    public void ABoostCannotChangeThePast()
    {
        RealmState realm = NewRealm();
        Assert.Throws<InvalidOperationException>(() => Boosts.TryStart(realm, Born.AddHours(1)));
    }
}
