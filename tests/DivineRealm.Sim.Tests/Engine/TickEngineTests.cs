using DivineRealm.Data;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

namespace DivineRealm.Sim.Tests.Engine;

public class TickEngineTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();

    private static Realm NewRealm(ulong seed = 11) =>
        RealmGenerator.Generate(Data, seed, "Test", DateTimeOffset.UnixEpoch);

    [Fact]
    public void SameSeedGivesSameHistory()
    {
        Realm a = NewRealm();
        Realm b = NewRealm();
        TickEngine.Advance(a, Data, 200 * Realm.TicksPerYear);
        TickEngine.Advance(b, Data, 200 * Realm.TicksPerYear);

        Assert.Equal(RealmSerializer.ToJson(a), RealmSerializer.ToJson(b));
    }

    [Fact]
    public void SavingMidRunDoesNotChangeTheFuture()
    {
        // Run 100 years straight...
        Realm straight = NewRealm();
        TickEngine.Advance(straight, Data, 100 * Realm.TicksPerYear);

        // ...versus 37 years, save, load, then the remaining 63 years.
        Realm first = NewRealm();
        TickEngine.Advance(first, Data, 37 * Realm.TicksPerYear);
        Realm reloaded = RealmSerializer.FromJson(RealmSerializer.ToJson(first));
        TickEngine.Advance(reloaded, Data, 63 * Realm.TicksPerYear);

        Assert.Equal(RealmSerializer.ToJson(straight), RealmSerializer.ToJson(reloaded));
    }

    [Fact]
    public void EachStepIsOneSeason()
    {
        Realm realm = NewRealm();
        TickEngine.Step(realm, Data);
        Assert.Equal(1, realm.Tick);
        Assert.Equal(Season.Summer, realm.Season);

        TickEngine.Advance(realm, Data, 3);
        Assert.Equal(2, realm.Year);
        Assert.Equal(Season.Spring, realm.Season);
    }

    [Fact]
    public void FaithFormulaMatchesSpec()
    {
        // coins/day = population × faith per person (by stage) × (0.5 + 0.5 × stability) × bonuses.
        // The sample realm has 512.75 Ancient believers at 80% stability and no faith bonuses.
        Realm realm = TestRealms.Sample();
        // Stage faith is per 24 seasons; a real day holds TicksPerRealDay seasons.
        double expected = 512.75 * Data.Stage(CivStage.Ancient).FaithPerCapitaPerDay * 0.9
                          * Data.Balance.TicksPerRealDay / Realm.FaithSeasonsPerDay;

        Assert.Equal(expected, RealmStats.FaithPerDay(realm, Data), precision: 6);
    }

    [Fact]
    public void FaithIsPaidEachSeasonAndFractionsCarryOver()
    {
        Realm realm = NewRealm();
        long before = realm.Coins;
        double perDay = RealmStats.FaithPerDay(realm, Data);

        realm.SpeedMultiplier = 1; // new realms start fast; measure at x1

        // 24 seasons (6 realm years) should pay 24 seasons' share of a real day's faith.
        TickEngine.Advance(realm, Data, 24);

        double earned = realm.Coins - before + realm.CoinFraction;
        double expected = perDay * 24 / Data.Balance.TicksPerRealDay;
        Assert.InRange(earned, expected * 0.8, expected * 1.2); // population drifts a little meanwhile
    }

    [Fact]
    public void ShrineRaisesFaith()
    {
        Realm realm = NewRealm();
        string home = realm.Settlements[0].RegionId;
        double without = RealmStats.FaithPerDay(realm, Data);
        // The realm's talent may already give a faith bonus (e.g. Devout +4%).
        double bonusBefore = ModifierCalculator.Compute(realm, Data)[home].Multiplier(EffectType.FaithPct);

        realm.Buildings.Add(new PlacedBuilding { Id = "b1", BuildingId = "shrine", RegionId = home });
        double with = RealmStats.FaithPerDay(realm, Data);

        // Percentage bonuses add up: +4% talent and +10% shrine = +14%, not 1.04 × 1.10.
        Assert.Equal(without / bonusBefore * (bonusBefore + 0.10), with, precision: 6);
    }

    [Fact]
    public void BuildingProducesOnItsTimer()
    {
        Realm realm = NewRealm();
        realm.Buildings.Add(new PlacedBuilding
        {
            Id = "b1", BuildingId = "moon_pool", RegionId = realm.Regions[0].Id,
            PlacedAtTick = 0, NextOutputTick = 10 * Realm.TicksPerYear, // first dew after 10 years
        });

        TickEngine.Advance(realm, Data, 10 * Realm.TicksPerYear);
        Assert.Equal(0, realm.Inventory.ResourceAmount("dew"));

        TickEngine.Advance(realm, Data, 1);
        Assert.Equal(1, realm.Inventory.ResourceAmount("dew"));

        TickEngine.Advance(realm, Data, 10 * Realm.TicksPerYear);
        Assert.Equal(2, realm.Inventory.ResourceAmount("dew"));
    }

    [Fact]
    public void ExpiredCommandsAreRemoved()
    {
        Realm realm = NewRealm();
        realm.ActiveCommands.Add(new ActiveCommand { CommandId = "focus_farming", RegionId = realm.Regions[0].Id, ExpiresAtTick = 2 });

        TickEngine.Advance(realm, Data, 2);
        Assert.Single(realm.ActiveCommands);

        TickEngine.Step(realm, Data);
        Assert.Empty(realm.ActiveCommands);
    }

    [Fact]
    public void ChronicleIsTrimmed()
    {
        Realm realm = NewRealm();
        for (int i = 0; i < 1000; i++)
            realm.AddChronicle($"entry {i}", Data.Balance.ChronicleLength);

        Assert.Equal(Data.Balance.ChronicleLength, realm.Chronicle.Count);
        Assert.Equal("entry 999", realm.Chronicle[^1].Text);
    }
}
