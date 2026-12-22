using Realmforge.Sim.Time;
using Realmforge.Sim.Zones;

namespace Realmforge.Sim.Tests;

/// <summary>The colony: the starting zone, pathfinding, pawns at work, raids, and player orders.</summary>
public class ZoneTests
{
    private static Zone NewZone(ulong seed = 7) => ZoneGenerator.Generate(seed);

    private static void RunDays(Zone zone, double days)
    {
        long ticks = (long)(days * ZoneRules.TicksPerDay);
        for (long t = 0; t < ticks; t++) ZoneSim.Tick(zone);
    }

    private static int Centre(Zone zone) => zone.Index(zone.ShrineX, zone.ShrineY);

    // ---------------------------------------------------------------- Starting zone

    [Fact]
    public void TheSameSeedMakesTheSameZone()
    {
        string a = RealmSerializer.ToJson(Wrap(NewZone(1))), b = RealmSerializer.ToJson(Wrap(NewZone(1)));
        string c = RealmSerializer.ToJson(Wrap(NewZone(2)));

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    private static RealmState Wrap(Zone zone) => new()
    {
        Name = "x", Seed = 1, CreatedUtc = DateTime.UnixEpoch, SimulatedToUtc = DateTime.UnixEpoch, Zone = zone,
    };

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void ANewZoneHasTheStartingPackage(ulong seed)
    {
        Zone zone = NewZone(seed);

        Assert.Equal(Structure.Shrine, zone.StructureAt(Centre(zone)));
        Assert.Equal(ZoneRules.StartingPawns, zone.Pawns.Count);
        Assert.Equal(3, zone.Pawns.Count(p => p.IsGuard));
        Assert.Equal(ZoneRules.StartingMeals, zone.TotalItems(ItemKind.Food));
        Assert.Equal(ZoneRules.StartingWood, zone.TotalItems(ItemKind.Wood));
        Assert.Equal(ZoneRules.StartingFarmSize * ZoneRules.StartingFarmSize, zone.Farm.Count(f => f == 1));
        Assert.All(zone.Pawns, p => Assert.True(zone.Passable(zone.Index(p.X, p.Y))));
        Assert.All(zone.Items, s => Assert.Equal(1, zone.Stockpile[zone.Index(s.X, s.Y)]));
        Assert.Equal(zone.Pawns.Count, zone.Pawns.Select(p => p.Name).Distinct().Count());
        Assert.True(zone.NextRaidTick >= ZoneRules.FirstRaidMinDay * ZoneRules.TicksPerDay);
    }

    [Fact]
    public void EveryPartOfTheHomeCanBeReachedFromTheShrine()
    {
        Zone zone = NewZone();
        var path = new List<int>();
        // Every stockpile and field tile must be walkable to from next to the shrine.
        for (int i = 0; i < zone.Plants.Length; i++)
        {
            if (zone.Stockpile[i] == 0 && zone.Farm[i] == 0) continue;
            Assert.True(Paths.PathTo(zone, zone.ShrineX + 1, zone.ShrineY, i, path), $"Tile {i % zone.Width},{i / zone.Width} can't be reached.");
        }
    }

    // ---------------------------------------------------------------- Pathfinding

    [Fact]
    public void PathsGoAroundWalls()
    {
        Zone zone = NewZone();
        int x = zone.ShrineX, y = zone.ShrineY + 5;
        // A wall across the path, with a gap at one end.
        for (int dx = -3; dx <= 3; dx++) zone.Structures[zone.Index(x + dx, y)] = (byte)Structure.Wall;
        var path = new List<int>();

        Assert.True(Paths.PathTo(zone, x, y - 1, zone.Index(x, y + 1), path));
        Assert.True(path.Count > 2, "The route should bend around the wall.");
        Assert.DoesNotContain(path, i => zone.StructureAt(i) == Structure.Wall);
    }

    [Fact]
    public void NoPathIntoAWalledRoom()
    {
        Zone zone = NewZone();
        int cx = zone.ShrineX + 10, cy = zone.ShrineY + 10;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (dx != 0 || dy != 0) zone.Structures[zone.Index(cx + dx, cy + dy)] = (byte)Structure.Wall;
        zone.Terrain[zone.Index(cx, cy)] = (byte)Terrain.Grass;

        Assert.False(Paths.PathTo(zone, zone.ShrineX + 1, zone.ShrineY, zone.Index(cx, cy), new List<int>()));
    }

    // ---------------------------------------------------------------- Pawns at work

    [Fact]
    public void BelieversSowTheFieldAndHarvestIt()
    {
        Zone zone = NewZone();

        RunDays(zone, 2);
        Assert.True(zone.Plants.Count(p => p == (byte)Plant.Crop) >= 50, "Most of the field should be sown within two days.");

        int food = zone.TotalItems(ItemKind.Food);
        RunDays(zone, 14); // crops on soil ripen in 12 days
        Assert.True(zone.TotalItems(ItemKind.Food) > food - 8 * 2.5 * 14 + 50, "Harvests should be adding food.");
    }

    [Fact]
    public void BelieversEatSleepAndPray()
    {
        Zone zone = NewZone();

        RunDays(zone, 5);

        Assert.All(zone.Pawns, p =>
        {
            Assert.True(p.Food > 0, $"{p.Name} is starving.");
            Assert.True(p.Rest > 0, $"{p.Name} is exhausted.");
            Assert.True(p.Worship > 0, $"{p.Name} hasn't prayed.");
        });
        Assert.True(zone.TotalItems(ItemKind.Food) < ZoneRules.StartingMeals, "Nobody has eaten.");
    }

    [Fact]
    public void OrderedWallsGetBuiltWithWood()
    {
        Zone zone = NewZone();
        int x = zone.ShrineX - 5, y = zone.ShrineY - 5; // inside the clearing: no trees

        Assert.Equal(5, ZoneActions.PlaceBlueprints(zone, Structure.Wall, x, y, x + 4, y));
        RunDays(zone, 2);

        Assert.Empty(zone.Blueprints);
        for (int dx = 0; dx < 5; dx++) Assert.Equal(Structure.Wall, zone.StructureAt(zone.Index(x + dx, y)));
    }

    [Fact]
    public void BelieversSleepInBedsOnceBuilt()
    {
        Zone zone = NewZone();
        int x = zone.ShrineX - 3, y = zone.ShrineY + 5;
        ZoneActions.PlaceBlueprints(zone, Structure.Bed, x, y, x + 1, y);

        bool usedBed = false;
        for (int t = 0; t < 3 * ZoneRules.TicksPerDay && !usedBed; t++)
        {
            ZoneSim.Tick(zone);
            usedBed = zone.Pawns.Any(p => p.Job is { Kind: JobKind.Sleep } j && j.Target >= 0 && zone.StructureAt(j.Target) == Structure.Bed);
        }
        Assert.True(usedBed);
    }

    [Fact]
    public void BelieversChopTreesWhenWoodRunsLow()
    {
        Zone zone = NewZone();
        int trees = zone.Plants.Count(p => p == (byte)Plant.Tree);
        // Order more walls than the starting wood covers.
        ZoneActions.PlaceBlueprints(zone, Structure.Wall, zone.ShrineX - 8, zone.ShrineY - 8, zone.ShrineX + 8, zone.ShrineY - 8);

        RunDays(zone, 3);

        Assert.True(zone.Plants.Count(p => p == (byte)Plant.Tree) < trees, "No trees were chopped.");
    }

    [Fact]
    public void HungryBelieversStarveWithoutFood()
    {
        Zone zone = NewZone();
        foreach (ItemStack s in zone.Items.ToList()) zone.RemoveItem(s);
        Array.Clear(zone.Farm);
        for (int i = 0; i < zone.Plants.Length; i++) if (zone.PlantAt(i) == Plant.BerryBush) zone.Plants[i] = 0;
        zone.Animals.Clear();
        zone.NextRaidTick = long.MaxValue;

        RunDays(zone, 5);

        Assert.Contains(zone.Log, e => e.Text.Contains("starved"));
    }

    [Fact]
    public void NothingGrowsInWinter()
    {
        Zone zone = ZoneGenerator.Generate(7, startTick: 270L * ZoneRules.TicksPerDay); // first day of winter
        Assert.Equal(Season.Winter, ZoneSim.SeasonAt(zone.Tick));

        RunDays(zone, 3);

        Assert.Equal(0, zone.Plants.Count(p => p == (byte)Plant.Crop)); // nobody sows in winter
    }

    // ---------------------------------------------------------------- Raids

    [Fact]
    public void WolvesRaidAndLeave()
    {
        Zone zone = NewZone();
        zone.NextRaidTick = zone.Tick + 1;

        RunDays(zone, 0.01);
        Assert.True(zone.RaidActive);
        Assert.Contains(zone.Log, e => e.Text.Contains("wolves is attacking"));

        RunDays(zone, 1);
        Assert.False(zone.RaidActive);
        Assert.DoesNotContain(zone.Animals, a => a.Kind == AnimalKind.Wolf && !a.Leaving);
    }

    [Fact]
    public void WallsKeepWolvesOut()
    {
        Zone zone = NewZone();
        // A ring of wall 5 tiles from the shrine; everyone is inside it.
        int r = 5;
        for (int y = zone.ShrineY - r; y <= zone.ShrineY + r; y++)
        for (int x = zone.ShrineX - r; x <= zone.ShrineX + r; x++)
            if (Math.Max(Math.Abs(x - zone.ShrineX), Math.Abs(y - zone.ShrineY)) == r)
            {
                zone.Structures[zone.Index(x, y)] = (byte)Structure.Wall;
                zone.Plants[zone.Index(x, y)] = 0;
            }
        Assert.All(zone.Pawns, p => Assert.True(Math.Max(Math.Abs(p.X - zone.ShrineX), Math.Abs(p.Y - zone.ShrineY)) < r));
        zone.NextRaidTick = zone.Tick + 1;

        RunDays(zone, 0.5);

        Assert.DoesNotContain(zone.Log, e => e.Text.Contains("killed by wolves"));
        Assert.All(zone.Pawns, p => Assert.Equal(ZoneRules.PawnMaxHealth, p.Health));
    }

    [Fact]
    public void GuardsFightWhileOthersFlee()
    {
        Zone zone = NewZone();
        zone.NextRaidTick = zone.Tick + 1;

        RunDays(zone, 0.02);

        Assert.All(zone.Pawns.Where(p => p.IsGuard), p => Assert.Equal(JobKind.Fight, p.Job?.Kind));
        Assert.All(zone.Pawns.Where(p => !p.IsGuard), p => Assert.Equal(JobKind.Flee, p.Job?.Kind));
    }

    [Fact]
    public void RaidsGrowWithTimeButNeverOutnumberHalfTheColony()
    {
        Assert.Equal(2, ZoneRules.RaidSize(day: 20, pawns: 8));
        Assert.Equal(4, ZoneRules.RaidSize(day: 300, pawns: 8));
        Assert.Equal(1, ZoneRules.RaidSize(day: 300, pawns: 2));
        Assert.Equal(1, ZoneRules.RaidSize(day: 300, pawns: 0));
    }

    // ---------------------------------------------------------------- Player orders

    [Fact]
    public void FarmsCanOnlyBeMarkedWhereCropsGrow()
    {
        Zone zone = NewZone();
        int water = Array.FindIndex(zone.Terrain, t => t == (byte)Terrain.Water);
        int wx = water % zone.Width, wy = water / zone.Width;

        Assert.Equal(0, ZoneActions.SetFarm(zone, wx, wy, wx, wy, farm: true));
        Assert.Equal(0, ZoneActions.SetFarm(zone, zone.ShrineX, zone.ShrineY, zone.ShrineX, zone.ShrineY, farm: true));
    }

    [Fact]
    public void UnmarkingAFieldStopsSowing()
    {
        Zone zone = NewZone();
        int marked = zone.Farm.Count(f => f == 1);

        Assert.Equal(marked, ZoneActions.SetFarm(zone, 0, 0, zone.Width - 1, zone.Height - 1, farm: false));
        RunDays(zone, 1);

        Assert.Equal(0, zone.Plants.Count(p => p == (byte)Plant.Crop));
    }

    [Fact]
    public void BlueprintsCantGoOnWaterTreesOrTheShrine()
    {
        Zone zone = NewZone();
        int tree = Array.FindIndex(zone.Plants, p => p == (byte)Plant.Tree);

        Assert.Equal(0, ZoneActions.PlaceBlueprints(zone, Structure.Wall, zone.ShrineX, zone.ShrineY, zone.ShrineX, zone.ShrineY));
        Assert.Equal(0, ZoneActions.PlaceBlueprints(zone, Structure.Wall, tree % zone.Width, tree / zone.Width, tree % zone.Width, tree / zone.Width));
        Assert.Equal(0, ZoneActions.PlaceBlueprints(zone, Structure.Shrine, 1, 1, 1, 1));
    }

    [Fact]
    public void HugeRectanglesAreClippedToTheMap()
    {
        Zone zone = NewZone();
        Assert.True(ZoneActions.SetFarm(zone, -100000, -100000, 100000, 100000, farm: false) > 0);
    }

    [Fact]
    public void RemovingAWallGivesBackHalfItsWood()
    {
        Zone zone = NewZone();
        int x = zone.ShrineX - 5, y = zone.ShrineY - 5; // inside the clearing: no trees
        zone.Structures[zone.Index(x, y)] = (byte)Structure.Wall;
        int wood = zone.TotalItems(ItemKind.Wood);

        Assert.Equal(1, ZoneActions.Remove(zone, x, y, x, y));
        Assert.Equal(Structure.None, zone.StructureAt(zone.Index(x, y)));
        Assert.Equal(wood + ZoneRules.WallWood / 2, zone.TotalItems(ItemKind.Wood));
    }

    [Fact]
    public void CancellingABlueprintReturnsDeliveredWood()
    {
        Zone zone = NewZone();
        int x = zone.ShrineX - 5, y = zone.ShrineY - 5; // inside the clearing: no trees
        ZoneActions.PlaceBlueprints(zone, Structure.Bed, x, y, x, y);
        zone.Blueprints[0].WoodDelivered = 10;
        int wood = zone.TotalItems(ItemKind.Wood);

        ZoneActions.Remove(zone, x, y, x, y);

        Assert.Empty(zone.Blueprints);
        Assert.Equal(wood + 10, zone.TotalItems(ItemKind.Wood));
    }

    [Theory]
    [InlineData(WorkType.Farm, 0, true)]
    [InlineData(WorkType.Farm, 4, true)]
    [InlineData(WorkType.Farm, 5, false)]
    [InlineData(WorkType.Farm, -1, false)]
    [InlineData((WorkType)99, 1, false)]
    public void PrioritiesMustBeZeroToFour(WorkType work, int priority, bool ok)
    {
        Zone zone = NewZone();
        Assert.Equal(ok, ZoneActions.SetPriority(zone, zone.Pawns[0].Id, work, priority));
    }

    [Fact]
    public void ABelieverWithFarmingOffNeverFarms()
    {
        Zone zone = NewZone();
        foreach (Pawn p in zone.Pawns) ZoneActions.SetPriority(zone, p.Id, WorkType.Farm, 0);

        RunDays(zone, 1);

        Assert.Equal(0, zone.Plants.Count(p => p == (byte)Plant.Crop));
    }
}
