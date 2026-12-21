using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Tests.Models;

public class InventoryTests
{
    [Fact]
    public void CardsStackAndRemove()
    {
        var inv = new Inventory();
        inv.AddCards("oak_grove", 2);
        inv.AddCards("oak_grove");

        Assert.Equal(3, inv.CardCount("oak_grove"));
        Assert.True(inv.TryRemoveCards("oak_grove", 2));
        Assert.Equal(1, inv.CardCount("oak_grove"));
    }

    [Fact]
    public void RemovingTooManyCardsFailsAndChangesNothing()
    {
        var inv = new Inventory();
        inv.AddCards("oak_grove", 1);

        Assert.False(inv.TryRemoveCards("oak_grove", 2));
        Assert.Equal(1, inv.CardCount("oak_grove"));
    }

    [Fact]
    public void EmptyStacksAreRemoved()
    {
        var inv = new Inventory();
        inv.AddCards("oak_grove", 1);
        inv.TryRemoveCards("oak_grove");

        Assert.Empty(inv.Cards);
        Assert.Equal(0, inv.CardCount("oak_grove"));
    }

    [Fact]
    public void ResourcesAddAndRemove()
    {
        var inv = new Inventory();
        inv.AddResource("dew", 5);

        Assert.False(inv.TryRemoveResource("dew", 6));
        Assert.True(inv.TryRemoveResource("dew", 5));
        Assert.Empty(inv.Resources);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveAmountsAreRejected(int amount)
    {
        var inv = new Inventory();
        Assert.Throws<ArgumentOutOfRangeException>(() => inv.AddCards("x", amount));
        Assert.Throws<ArgumentOutOfRangeException>(() => inv.TryRemoveCards("x", amount));
        Assert.Throws<ArgumentOutOfRangeException>(() => inv.AddResource("x", amount));
        Assert.Throws<ArgumentOutOfRangeException>(() => inv.TryRemoveResource("x", amount));
    }
}
