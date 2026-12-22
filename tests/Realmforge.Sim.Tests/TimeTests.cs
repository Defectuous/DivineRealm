using Realmforge.Sim.Time;
using Realmforge.Sim.Zones;

namespace Realmforge.Sim.Tests;

/// <summary>The realm calendar, the clock, and ad boosts.</summary>
public class TimeTests
{
    private static readonly DateTime Born = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static RealmState NewRealm(DateTime? born = null) => RealmSim.Create("Test", 42, born ?? Born);

    /// <summary>
    /// Moves the realm's clock without simulating the colony, for tests that only check
    /// time bookkeeping (simulating months of colony would make them slow).
    /// </summary>
    private static void SkipTo(RealmState realm, DateTime utc)
    {
        realm.RealmMs += RealmSim.RealmMsBetween(realm.SimulatedToUtc, utc, realm.BoostEndsUtc);
        realm.SimulatedToUtc = utc;
        if (realm.BoostEndsUtc <= utc) realm.BoostEndsUtc = null;
    }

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
    public void OneRealDayIsOneRealmYearAndTheColonyLivesThroughIt()
    {
        RealmState realm = NewRealm();

        long days = RealmSim.AdvanceTo(realm, Born.AddDays(1));

        Assert.Equal(360, days);
        Assert.Equal(new RealmDate(2, Season.Spring, 1, 0.0), Calendar.DateAt(realm.RealmMs));
        Assert.Equal(360L * ZoneRules.TicksPerDay, realm.Zone!.Tick); // the colony ran every tick
        Assert.True(realm.Believers >= 6, $"Only {realm.Believers} believers survived the first year.");
        Assert.True(realm.Faith > 6 * 360);
    }

    [Fact]
    public void ABelieverGivesOneFaithADay()
    {
        RealmState realm = NewRealm();

        RealmSim.AdvanceTo(realm, Born.AddMinutes(4 * 10)); // 10 days, before any raid

        Assert.Equal(8 * 10, realm.Faith);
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

        // Uneven steps, with fractions of a millisecond, across 3 real hours (45 realm days,
        // which includes the first wolf raid).
        DateTime t = Born;
        while (t < Born.AddHours(3))
        {
            t = t.AddTicks(7_777_777); // 0.7777777 s
            RealmSim.AdvanceTo(stepped, t);
        }
        RealmSim.AdvanceTo(once, t);

        // Not just the clock: every pawn, animal and plant must match exactly.
        Assert.Equal(RealmSerializer.ToJson(once), RealmSerializer.ToJson(stepped));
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
        Assert.Equal(0, RealmSim.AdvanceTo(realm, next.AddMilliseconds(-1)));
        Assert.Equal(1, RealmSim.AdvanceTo(realm, next));
    }

    // ---------------------------------------------------------------- Boosts

    [Fact]
    public void ABoostRunsTimeTenTimesFaster()
    {
        RealmState realm = NewRealm();
        Assert.Equal(BoostStart.Started, Boosts.TryStart(realm, Born));

        // 12 real minutes at 10× = 2 real hours at 1× = 30 realm days.
        Assert.Equal(30, RealmSim.AdvanceTo(realm, Born.AddMinutes(12)));
        Assert.Equal(Born.AddHours(2), realm.BoostEndsUtc);
    }

    [Fact]
    public void ABoostLastsTwoHoursThenTimeIsNormalAgain()
    {
        // 2 hours at 10× (300 days), then 4 minutes at 1× (1 day).
        long realmMs = RealmSim.RealmMsBetween(Born, Born.AddHours(2).AddMinutes(4), Born.AddHours(2));
        Assert.Equal(301 * Calendar.MsPerDay, realmMs);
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
        SkipTo(realm, Born.AddMinutes(2));               // half a day at 1×
        Boosts.TryStart(realm, realm.SimulatedToUtc);    // boost ends at Born + 2h 2min
        DateTime boostEnd = Born.AddHours(2).AddMinutes(2);
        // 6 s before the end: 300.25 days done, 0.75 of a day to go. The last 6 boosted
        // seconds cover 0.25; the remaining half day takes 2 minutes at 1×.
        SkipTo(realm, boostEnd.AddSeconds(-6));
        Assert.Equal(boostEnd.AddMinutes(2), RealmSim.NextDayEndsUtc(realm));
    }

    [Fact]
    public void OnlyOneBoostAtATime()
    {
        RealmState realm = NewRealm();
        Boosts.TryStart(realm, Born);
        SkipTo(realm, Born.AddMinutes(30));

        Assert.Equal(BoostStart.AlreadyRunning, Boosts.TryStart(realm, realm.SimulatedToUtc));
        Assert.Equal(Born.AddHours(2), realm.BoostEndsUtc);
        Assert.Equal(5, Boosts.LeftToday(realm, realm.SimulatedToUtc)); // the refused one wasn't used up

        SkipTo(realm, Born.AddHours(2));
        Assert.Equal(BoostStart.Started, Boosts.TryStart(realm, realm.SimulatedToUtc));
    }

    [Fact]
    public void SixBoostsADayThenTheyResetAtMidnightUtc()
    {
        DateTime midnight = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        RealmState realm = NewRealm(midnight);
        for (int i = 0; i < Boosts.PerDay; i++)
        {
            SkipTo(realm, midnight.AddHours(2 * i));
            Assert.Equal(BoostStart.Started, Boosts.TryStart(realm, realm.SimulatedToUtc));
        }

        SkipTo(realm, midnight.AddHours(12));
        Assert.Equal(BoostStart.NoneLeft, Boosts.TryStart(realm, realm.SimulatedToUtc));
        Assert.Equal(0, Boosts.LeftToday(realm, realm.SimulatedToUtc));

        DateTime tomorrow = midnight.AddDays(1);
        SkipTo(realm, tomorrow);
        Assert.Equal(Boosts.PerDay, Boosts.LeftToday(realm, tomorrow));
        Assert.Equal(BoostStart.Started, Boosts.TryStart(realm, tomorrow));
    }

    [Fact]
    public void ABoostCannotChangeThePast()
    {
        RealmState realm = NewRealm();
        Assert.Throws<InvalidOperationException>(() => Boosts.TryStart(realm, Born.AddHours(1)));
    }
}
