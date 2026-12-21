using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Tests.Models;

public class RealmTests
{
    [Theory]
    [InlineData(0, 1, Season.Spring)]
    [InlineData(1, 1, Season.Summer)]
    [InlineData(3, 1, Season.Winter)]
    [InlineData(4, 2, Season.Spring)]
    [InlineData(13, 4, Season.Summer)]
    public void TickMapsToYearAndSeason(long tick, long expectedYear, Season expectedSeason)
    {
        Realm realm = TestRealms.Sample();
        realm.Tick = tick;

        Assert.Equal(expectedYear, realm.Year);
        Assert.Equal(expectedSeason, realm.Season);
    }

    [Fact]
    public void TotalsAreSummedFromParts()
    {
        Realm realm = TestRealms.Sample();

        Assert.Equal(100_000, realm.AreaKm2);
        Assert.Equal(512.75, realm.TotalPopulation);
    }
}
