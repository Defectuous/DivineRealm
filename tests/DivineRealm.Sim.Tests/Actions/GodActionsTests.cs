using DivineRealm.Data;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Time;

namespace DivineRealm.Sim.Tests.Actions;

public class GodActionsTests
{
    private static readonly GameData Data = GameDataLoader.LoadDefault();

    private static Realm NewRealm() => RealmGenerator.Generate(Data, 21, "Actions", DateTimeOffset.UnixEpoch);

    // ---------------------------------------------------------------- Buying

    [Fact]
    public void BuyingDeductsCoinsAndAddsCards()
    {
        Realm realm = NewRealm();
        long price = Data.ShopItemsById["berry_thicket"].Price;

        ActionResult result = GodActions.Buy(realm, Data, "berry_thicket", 2);

        Assert.True(result.Success, result.Message);
        Assert.Equal(Data.Balance.StartingCoins - 2 * price, realm.Coins);
        Assert.Equal(2, realm.Inventory.CardCount("berry_thicket"));
    }

    [Fact]
    public void CannotBuyWithoutEnoughCoins()
    {
        Realm realm = NewRealm();
        realm.Coins = 5;

        ActionResult result = GodActions.Buy(realm, Data, "shrine");

        Assert.False(result.Success);
        Assert.Equal(5, realm.Coins);
        Assert.Equal(0, realm.Inventory.CardCount("shrine"));
    }

    [Fact]
    public void LockedItemsNeedTheirStage()
    {
        Realm realm = NewRealm();
        realm.Coins = 100_000;

        Assert.False(GodActions.Buy(realm, Data, "school").Success); // needs Ancient

        realm.Settlements[0].Stage = CivStage.Ancient;
        Assert.True(GodActions.Buy(realm, Data, "school").Success);
    }

    [Fact]
    public void UnknownItemFailsCleanly()
    {
        Realm realm = NewRealm();
        Assert.False(GodActions.Buy(realm, Data, "dragon").Success);
        Assert.Equal(Data.Balance.StartingCoins, realm.Coins);
    }

    // ---------------------------------------------------------------- Placing

    [Fact]
    public void PlacingABuildingUsesTheCard()
    {
        Realm realm = NewRealm();
        GodActions.Buy(realm, Data, "shrine");

        ActionResult result = GodActions.Place(realm, Data, "shrine", "r1");

        Assert.True(result.Success, result.Message);
        Assert.Equal(0, realm.Inventory.CardCount("shrine"));
        PlacedBuilding building = Assert.Single(realm.Buildings);
        Assert.Equal("shrine", building.BuildingId);
        Assert.Equal("r1", building.RegionId);
    }

    [Fact]
    public void PlacingOnABadTargetKeepsTheCard()
    {
        Realm realm = NewRealm();
        GodActions.Buy(realm, Data, "shrine");

        Assert.False(GodActions.Place(realm, Data, "shrine", "r99").Success);
        Assert.Equal(1, realm.Inventory.CardCount("shrine"));
        Assert.Empty(realm.Buildings);
    }

    [Fact]
    public void ProducingBuildingGetsItsFirstTimer()
    {
        Realm realm = NewRealm();
        realm.Tick = 10;
        realm.Settlements[0].Stage = CivStage.Ancient;
        realm.Coins = 10_000;
        GodActions.Buy(realm, Data, "moon_pool");
        GodActions.Place(realm, Data, "moon_pool", "r1");

        Assert.Equal(10 + 10 * Realm.TicksPerYear, realm.Buildings[0].NextOutputTick); // dew every 10 years
    }

    [Fact]
    public void CreaturesOnlyLiveInSuitableBiomes()
    {
        Realm realm = NewRealm();
        realm.Coins = 1000;
        GodActions.Buy(realm, Data, "goat_flock"); // goats: Mountain/Tundra only

        // r1 is always grassland.
        ActionResult result = GodActions.Place(realm, Data, "goat_flock", "r1");
        Assert.False(result.Success);
        Assert.Contains("can't live", result.Message);
    }

    [Fact]
    public void ReleasingCreaturesAddsToThePopulation()
    {
        Realm realm = NewRealm();
        double before = realm.Species.Where(p => p.RegionId == "r1" && p.SpeciesId == "deer").Sum(p => p.Count);
        GodActions.Buy(realm, Data, "deer_herd");

        Assert.True(GodActions.Place(realm, Data, "deer_herd", "r1").Success);

        double after = realm.Species.Where(p => p.RegionId == "r1" && p.SpeciesId == "deer").Sum(p => p.Count);
        Assert.Equal(before + Data.ShopItemsById["deer_herd"].Quantity, after);
    }

    [Fact]
    public void TrainingCreatesSoldiersOverTime()
    {
        Realm realm = NewRealm();
        GodActions.Buy(realm, Data, "hunting_drills");
        Assert.True(GodActions.Place(realm, Data, "hunting_drills", "s1").Success);

        TickEngine.Advance(realm, Data, 20 * Realm.TicksPerYear);

        ArmyUnit unit = Assert.Single(realm.Army);
        Assert.True(unit.Count > 0);
        Assert.Equal("s1", unit.HomeSettlementId);
    }

    [Fact]
    public void WeaponsMultiplyUnitPower()
    {
        Realm realm = NewRealm();
        realm.Army.Add(new ArmyUnit { Id = "u1", Name = "Test", RegionId = "r1", Count = 100 });
        double before = RealmStats.UnitPower(realm.Army[0], Data);

        GodActions.Buy(realm, Data, "stone_spears");
        Assert.True(GodActions.Place(realm, Data, "stone_spears", "u1").Success);

        Assert.Equal(before * Data.GearById["stone_spears"].PowerMultiplier, RealmStats.UnitPower(realm.Army[0], Data), precision: 6);
    }

    // ---------------------------------------------------------------- Selling

    [Fact]
    public void SellingResourcesEarnsCoins()
    {
        Realm realm = NewRealm();
        realm.Inventory.AddResource("dew", 2);

        Assert.True(GodActions.Sell(realm, Data, "dew", 2).Success);

        Assert.Equal(Data.Balance.StartingCoins + 2 * Data.ResourcesById["dew"].SellPrice, realm.Coins);
        Assert.Equal(0, realm.Inventory.ResourceAmount("dew"));
    }

    [Fact]
    public void SellingCardsRefundsPartOfThePrice()
    {
        Realm realm = NewRealm();
        GodActions.Buy(realm, Data, "shrine");
        long afterBuying = realm.Coins;

        Assert.True(GodActions.Sell(realm, Data, "shrine", 1).Success);

        long refund = (long)(Data.ShopItemsById["shrine"].Price * Data.Balance.CardSellbackFraction);
        Assert.Equal(afterBuying + refund, realm.Coins);
    }

    [Fact]
    public void CannotSellWhatYouDontHave()
    {
        Realm realm = NewRealm();
        Assert.False(GodActions.Sell(realm, Data, "dew", 1).Success);
        Assert.Equal(Data.Balance.StartingCoins, realm.Coins);
    }

    // ---------------------------------------------------------------- Commands

    [Fact]
    public void ModifierCommandAppliesAndCosts()
    {
        Realm realm = NewRealm();
        double foodBonusBefore = ModifierCalculator.Compute(realm, Data)["r1"][EffectType.FoodProductionPct];

        ActionResult result = GodActions.IssueCommand(realm, Data, "focus_farming", "s1");

        Assert.True(result.Success, result.Message);
        Assert.Equal(Data.Balance.StartingCoins - Data.CommandsById["focus_farming"].Cost, realm.Coins);
        Assert.Equal(foodBonusBefore + 25, ModifierCalculator.Compute(realm, Data)["r1"][EffectType.FoodProductionPct]);
    }

    [Fact]
    public void HuntingBanStopsHunting()
    {
        Realm realm = NewRealm();
        Assert.True(GodActions.IssueCommand(realm, Data, "ban_hunting", "r1").Success);
        Assert.True(ModifierCalculator.Compute(realm, Data)["r1"][EffectType.HuntingBan] > 0);
    }

    [Fact]
    public void FoundCityCreatesASettlement()
    {
        Realm realm = NewRealm();
        realm.Settlements[0].Population = 400;
        string target = realm.Regions[0].NeighborIds[0];

        ActionResult result = GodActions.IssueCommand(realm, Data, "found_city", target);

        Assert.True(result.Success, result.Message);
        Assert.Equal(2, realm.Settlements.Count);
        Assert.Equal(target, realm.Settlements[1].RegionId);
        Assert.Equal(400, realm.TotalPopulation, precision: 6); // people moved, none created
    }

    [Fact]
    public void FoundCityFailsFarFromBelievers()
    {
        Realm realm = NewRealm();
        // Find a region that isn't r1 and doesn't border it.
        Region? far = realm.Regions.FirstOrDefault(r => r.Id != "r1" && !r.NeighborIds.Contains("r1"));
        if (far is null) return; // this map has no such region; nothing to test

        Assert.False(GodActions.IssueCommand(realm, Data, "found_city", far.Id).Success);
        Assert.Single(realm.Settlements);
        Assert.Equal(Data.Balance.StartingCoins, realm.Coins); // failed commands are free
    }

    [Fact]
    public void CommandWithMissingTargetFails()
    {
        Realm realm = NewRealm();
        Assert.False(GodActions.IssueCommand(realm, Data, "focus_farming", null).Success);
        Assert.False(GodActions.IssueCommand(realm, Data, "focus_farming", "s42").Success);
        Assert.Equal(Data.Balance.StartingCoins, realm.Coins);
    }

    // ---------------------------------------------------------------- Speed and formation

    [Fact]
    public void SpeedMustBeAnOption()
    {
        Realm realm = NewRealm();
        Assert.False(GodActions.SetSpeed(realm, Data, 3).Success);
        Assert.True(GodActions.SetSpeed(realm, Data, 2).Success);
        Assert.Equal(2, realm.SpeedMultiplier);
    }

    [Fact]
    public void FasterSpeedsUnlockWithTheAges()
    {
        Realm realm = NewRealm();
        Settlement s = realm.Settlements[0];

        Assert.True(GodActions.SetSpeed(realm, Data, Data.Balance.FreeStartSpeed).Success); // the free start
        Assert.False(GodActions.SetSpeed(realm, Data, 50).Success); // unlocks at Tier 4

        s.Stage = Data.Balance.SpeedOptions.First(o => o.Multiplier == 50).UnlockStage;
        Assert.True(GodActions.SetSpeed(realm, Data, 50).Success);
        Assert.False(GodActions.SetSpeed(realm, Data, 500).Success); // still locked
        Assert.Equal(50, realm.SpeedMultiplier);
    }

    [Fact]
    public void TheFirstBlessingSlowsAFreeStartSpeedThatIsNotUnlockedYet()
    {
        Realm realm = NewRealm();
        realm.SpeedMultiplier = Data.Balance.FreeStartSpeed;
        Settlement s = MakeReadyForAncient(realm);

        Assert.True(GodActions.Ascend(realm, Data, s.Id).Success);

        Assert.Equal(TimeController.FastestUnlocked(realm, Data), realm.SpeedMultiplier);
        Assert.True(realm.SpeedMultiplier < Data.Balance.FreeStartSpeed);
        Assert.Contains(realm.Chronicle, e => e.Text.Contains("free fast start is over"));
    }

    [Fact]
    public void FormationsRespectStage()
    {
        Realm realm = NewRealm();
        realm.Army.Add(new ArmyUnit { Id = "u1", Name = "Test", RegionId = "r1", Count = 10 });

        Assert.False(GodActions.SetFormation(realm, Data, "u1", "phalanx").Success); // needs Ancient
        Assert.True(GodActions.SetFormation(realm, Data, "u1", "skirmish").Success);
        Assert.Equal("skirmish", realm.Army[0].FormationId);
    }

    // ---------------------------------------------------------------- Ascension

    /// <summary>Gives the first settlement everything it needs for the Ancient age.</summary>
    private static Settlement MakeReadyForAncient(Realm realm)
    {
        Settlement s = realm.Settlements[0];
        StageDef ancient = Data.Stage(CivStage.Ancient);
        s.Population = Math.Max(s.Population, ancient.MinPopulation + 50);
        s.Knowledge = Math.Max(s.Knowledge, ancient.MinKnowledge + 10);
        s.FoodStock = (long)(s.Population * 10);
        s.Stability = 1;
        return s;
    }

    [Fact]
    public void CannotAscendBeforeRequirementsAreMet()
    {
        Realm realm = NewRealm();
        Settlement s = realm.Settlements[0];
        s.Knowledge = 0;

        ActionResult result = GodActions.Ascend(realm, Data, s.Id);

        Assert.False(result.Success);
        Assert.Equal(CivStage.Barbarian, s.Stage);
    }

    [Fact]
    public void AscendingAdvancesTheStageAndChargesTheCost()
    {
        Realm realm = NewRealm();
        Settlement s = MakeReadyForAncient(realm);
        Assert.Empty(ExpansionSystem.MissingRequirements(realm, Data, s));
        long before = realm.Coins;

        ActionResult result = GodActions.Ascend(realm, Data, s.Id);

        Assert.True(result.Success, result.Message);
        Assert.Equal(CivStage.Ancient, s.Stage);
        Assert.Equal(before - Data.Stage(CivStage.Ancient).AscensionCost, realm.Coins);
    }

    [Fact]
    public void AscendingNeedsEnoughCoins()
    {
        Realm realm = NewRealm();
        Settlement s = MakeReadyForAncient(realm);
        s.Stage = CivStage.Ancient; // the next step (Mortal) costs coins
        long cost = RealmStats.BlessingCost(realm, Data, s, CivStage.Mortal);
        Assert.True(cost >= Data.Stage(CivStage.Mortal).AscensionCost); // the listed price is the minimum
        realm.Coins = cost - 1;

        ActionResult result = GodActions.Ascend(realm, Data, s.Id);

        Assert.False(result.Success);
        Assert.Equal(CivStage.Ancient, s.Stage);
        Assert.Equal(cost - 1, realm.Coins);
    }

    [Fact]
    public void BlessingABiggerTownCostsMore()
    {
        Realm realm = NewRealm();
        Settlement s = realm.Settlements[0];
        s.Stage = CivStage.Tier3;
        s.Stability = 1;

        s.Population = 10;
        long small = RealmStats.BlessingCost(realm, Data, s, CivStage.Tier4);
        s.Population = 1_000_000;
        long big = RealmStats.BlessingCost(realm, Data, s, CivStage.Tier4);

        Assert.Equal(Data.Stage(CivStage.Tier4).AscensionCost, small); // a tiny town pays the minimum
        Assert.True(big > small);
        // A big town pays blessingFaithDays days of its own faith.
        Modifiers mods = ModifierCalculator.Compute(realm, Data)[s.RegionId];
        double faithDays = Data.Stage(CivStage.Tier4).BlessingFaithDays * RealmStats.SettlementFaithPerDay(s, Data, mods);
        Assert.Equal((long)Math.Round(faithDays), big);
    }

    // ---------------------------------------------------------------- Livestock

    [Fact]
    public void PlacingLivestockCreatesAHerd()
    {
        Realm realm = NewRealm();
        Settlement s = realm.Settlements[0]; // region 0 is always grassland: goats are fine
        Assert.True(GodActions.Buy(realm, Data, "goat_herd").Success);

        ActionResult result = GodActions.Place(realm, Data, "goat_herd", s.Id);

        Assert.True(result.Success, result.Message);
        Herd herd = Assert.Single(realm.Herds);
        Assert.Equal("goat", herd.LivestockId);
        Assert.Equal(s.Id, herd.SettlementId);
        Assert.Equal(Data.ShopItemsById["goat_herd"].Quantity, herd.Count);
        Assert.Equal(0, realm.Inventory.CardCount("goat_herd"));
    }

    [Fact]
    public void LivestockNeedsItsStage()
    {
        Realm realm = NewRealm();
        Settlement s = realm.Settlements[0];
        realm.Inventory.AddCards("cattle_herd", 1); // given directly, as if bought earlier

        Assert.False(GodActions.Place(realm, Data, "cattle_herd", s.Id).Success); // needs Mortal
        Assert.Empty(realm.Herds);

        s.Stage = CivStage.Mortal;
        Assert.True(GodActions.Place(realm, Data, "cattle_herd", s.Id).Success);
    }

    [Fact]
    public void HerdsFeedTheirSettlement()
    {
        // Two identical realms; one gets a goat herd. Herd meat is extra food, so that
        // settlement ends up with more people or more food in store.
        // (Herds also graze, so wild grazers nearby get a little less to eat.)
        Realm plain = NewRealm();
        Realm herding = NewRealm();
        Settlement s = herding.Settlements[0];
        herding.Herds.Add(new Herd { LivestockId = "goat", SettlementId = s.Id, Count = s.Population });

        TickEngine.Advance(plain, Data, 10 * Realm.TicksPerYear);
        TickEngine.Advance(herding, Data, 10 * Realm.TicksPerYear);

        Assert.True(herding.Herds[0].Count > 0, "herd died out");
        Settlement p = plain.Settlements[0], h = herding.Settlements[0];
        Assert.True(h.Population + h.FoodStock > p.Population + p.FoodStock,
            $"herding pop {h.Population:N0} food {h.FoodStock:N0} vs plain pop {p.Population:N0} food {p.FoodStock:N0}");
    }

    [Fact]
    public void BlessingCostsDoubleEveryTier()
    {
        // Tier 1 = 15,000, then x2 per tier up to Tier 10, and x2 again for a Growth Road.
        long expected = 15_000;
        for (CivStage stage = CivStage.Tier1; stage <= CivStage.Tier10; stage++) // enums count like ints
        {
            Assert.Equal(expected, Data.Stage(stage).AscensionCost);
            expected *= 2;
        }
        Assert.Equal(expected, Data.Stage(CivStage.Cultivation).AscensionCost);
    }

    [Fact]
    public void Tier10NeedsAGrowthRoadBeforeAscending()
    {
        Realm realm = NewRealm();
        Settlement s = realm.Settlements[0];
        s.Stage = CivStage.Tier10;
        realm.Coins = 100_000_000;

        Assert.Null(ExpansionSystem.NextStage(realm, s));
        Assert.False(GodActions.Ascend(realm, Data, s.Id).Success);

        realm.ChosenRoad = CivStage.Martial;
        Assert.Equal(CivStage.Martial, ExpansionSystem.NextStage(realm, s));
    }
}
