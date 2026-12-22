using Realmforge.Sim.Time;

namespace Realmforge.Sim.Zones;

/// <summary>
/// Runs the zone one tick (2 realm minutes) at a time: needs, pawns, animals, raids.
/// Once a realm day it also grows plants and checks for newcomers.
/// Everything random comes from the zone's own generator, so a realm replays exactly.
/// </summary>
public static class ZoneSim
{
    public static void Tick(Zone zone)
    {
        long tick = zone.Tick;

        if (tick == zone.NextRaidTick) StartRaid(zone);
        if (zone.RaidEndsTick > 0 && tick >= zone.RaidEndsTick) EndRaid(zone);

        // A copy of the list, because pawns can die (and leave the list) during the loop.
        foreach (Pawn pawn in zone.Pawns.ToArray()) PawnAi.Tick(zone, pawn);
        foreach (Animal animal in zone.Animals.ToArray()) AnimalAi.Tick(zone, animal);

        zone.Tick = tick + 1;
        if (zone.Tick % ZoneRules.TicksPerDay == 0) DailyTick(zone);
    }

    /// <summary>The season on a given zone tick.</summary>
    public static Season SeasonAt(long tick) =>
        (Season)(tick / ZoneRules.TicksPerDay % Calendar.DaysPerYear / Calendar.DaysPerSeason);

    // ---------------------------------------------------------------- Once a day

    private static void DailyTick(Zone zone)
    {
        long day = zone.Tick / ZoneRules.TicksPerDay;
        bool winter = SeasonAt(zone.Tick) == Season.Winter;
        var rng = zone.Rng;

        // Plants grow, except in winter.
        if (!winter)
        {
            for (int i = 0; i < zone.Plants.Length; i++)
            {
                switch (zone.PlantAt(i))
                {
                    case Plant.Crop:
                        double factor = zone.TerrainAt(i) == Terrain.Soil ? 1 : ZoneRules.GrassGrowthFactor;
                        zone.Growth[i] = Grow(zone.Growth[i], factor / ZoneRules.CropGrowDays);
                        break;
                    case Plant.BerryBush:
                        zone.Growth[i] = Grow(zone.Growth[i], 1 / ZoneRules.BerryRegrowDays);
                        break;
                }
            }
            // New trees take root now and then, far from home.
            if (rng.Chance(ZoneRules.TreeSpawnPerDay))
            {
                int x = rng.Next(zone.Width), y = rng.Next(zone.Height), i = zone.Index(x, y);
                bool farFromHome = Math.Abs(x - zone.ShrineX) + Math.Abs(y - zone.ShrineY) > 10;
                if (farFromHome && zone.TerrainAt(i) is Terrain.Grass or Terrain.Soil && zone.PlantAt(i) == Plant.None
                    && zone.StructureAt(i) == Structure.None && zone.Farm[i] == 0 && zone.BlueprintAt(x, y) is null)
                    zone.Plants[i] = (byte)Plant.Tree;
            }
        }

        // The wounded heal slowly, if fed.
        foreach (Pawn pawn in zone.Pawns)
            if (pawn.Food > 0) pawn.Health = Math.Min(ZoneRules.PawnMaxHealth, pawn.Health + ZoneRules.HealPerDay);

        // A new year: everyone is a year older.
        if (day % Calendar.DaysPerYear == 0)
            foreach (Pawn pawn in zone.Pawns) pawn.Age++;

        // Wanderers join a colony that's short of people.
        if (zone.Pawns.Count < ZoneRules.WandererCap
            && rng.Chance(zone.Pawns.Count == 0 ? ZoneRules.WandererPerDayWhenEmpty : ZoneRules.WandererPerDay))
        {
            if (ZoneGenerator.TryPickSpawnTile(zone, nearEdge: true, out int x, out int y))
            {
                Pawn pawn = ZoneGenerator.NewPawn(zone);
                (pawn.X, pawn.Y) = (x, y);
                zone.Pawns.Add(pawn);
                zone.AddLog($"{pawn.Name}, a wanderer, has come to worship you.", LogKind.Good);
            }
        }

        // Deer wander in when the herd is small.
        int deer = zone.Animals.Count(a => a.Kind == AnimalKind.Deer);
        if (deer < ZoneRules.DeerCapacity && rng.Chance(ZoneRules.DeerArrivePerDay))
            ZoneGenerator.SpawnAtEdgeOrFar(zone, AnimalKind.Deer, nearEdge: true);
    }

    /// <summary>
    /// Adds growth, landing exactly on 1 when ripe. (Adding 1/12 twelve times in floating
    /// point can end at 0.9999999, which would never count as ripe.)
    /// </summary>
    private static float Grow(float growth, double amount)
    {
        double next = growth + amount;
        return next >= 0.999 ? 1f : (float)next;
    }

    // ---------------------------------------------------------------- Raids

    private static void StartRaid(Zone zone)
    {
        long day = zone.Tick / ZoneRules.TicksPerDay;
        int size = ZoneRules.RaidSize(day, zone.Pawns.Count);
        // The whole pack comes in from one spot on the edge.
        Animal? leader = ZoneGenerator.SpawnAtEdgeOrFar(zone, AnimalKind.Wolf, nearEdge: true);
        if (leader is not null)
        {
            for (int n = 1; n < size; n++)
            {
                Animal? wolf = ZoneGenerator.SpawnAtEdgeOrFar(zone, AnimalKind.Wolf, nearEdge: true);
                if (wolf is not null) (wolf.X, wolf.Y) = (leader.X, leader.Y);
            }
            zone.AddLog($"A pack of {size} wolves is attacking!", LogKind.Bad);
        }
        zone.RaidEndsTick = zone.Tick + ZoneRules.RaidLengthTicks;
        zone.NextRaidTick = zone.Tick + zone.Rng.Next(ZoneRules.RaidGapMinDays, ZoneRules.RaidGapMaxDays + 1) * (long)ZoneRules.TicksPerDay
                            + zone.Rng.Next(ZoneRules.TicksPerDay);
    }

    private static void EndRaid(Zone zone)
    {
        zone.RaidEndsTick = 0;
        bool any = false;
        foreach (Animal wolf in zone.Animals.Where(a => a.Kind == AnimalKind.Wolf && !a.Leaving))
        {
            wolf.Leaving = true;
            wolf.Path.Clear();
            any = true;
        }
        if (any) zone.AddLog("The wolves give up and slink away.");
    }

    // ---------------------------------------------------------------- Shared helpers

    /// <summary>Moves one step along a path. Returns false if the next step is now blocked.</summary>
    internal static bool Step(Zone zone, List<int> path, out int x, out int y, int fromX, int fromY)
    {
        (x, y) = (fromX, fromY);
        if (path.Count == 0) return true;
        int next = path[0];
        if (!zone.Passable(next)) { path.Clear(); return false; }
        path.RemoveAt(0);
        (x, y) = (next % zone.Width, next / zone.Width);
        return true;
    }

    /// <summary>Puts goods on a tile, or the nearest tile with room for them.</summary>
    internal static void Drop(Zone zone, int x, int y, ItemKind kind, int count)
    {
        var scratch = new List<int>();
        while (count > 0)
        {
            int spot = Paths.FindNearest(zone, x, y, i =>
            {
                ItemStack? s = zone.ItemAt(i);
                return zone.Passable(i) && (s is null || (s.Kind == kind && s.Count < ZoneRules.StackLimit));
            }, scratch, maxSteps: 12);
            if (spot < 0) return; // nowhere nearby: the goods are lost
            int sx = spot % zone.Width, sy = spot / zone.Width;
            ItemStack? stack = zone.ItemAt(sx, sy);
            if (stack is null)
            {
                stack = new ItemStack { X = sx, Y = sy, Kind = kind };
                zone.AddItem(stack);
            }
            int add = Math.Min(count, ZoneRules.StackLimit - stack.Count);
            stack.Count += add;
            count -= add;
        }
    }

    /// <summary>Takes up to <paramref name="max"/> goods from a tile. Returns how many were taken.</summary>
    internal static int Take(Zone zone, int x, int y, ItemKind kind, int max)
    {
        ItemStack? stack = zone.ItemAt(x, y);
        if (stack is null || stack.Kind != kind) return 0;
        int taken = Math.Min(max, stack.Count);
        stack.Count -= taken;
        if (stack.Count == 0) zone.RemoveItem(stack);
        return taken;
    }

    /// <summary>Moves pawns, animals and goods off a tile that just became a wall.</summary>
    internal static void Evict(Zone zone, int x, int y)
    {
        var scratch = new List<int>();
        int spot = Paths.FindNearest(zone, x, y, i => zone.Passable(i), scratch, maxSteps: 10);
        if (spot < 0) return;
        int sx = spot % zone.Width, sy = spot / zone.Width;
        foreach (Pawn p in zone.Pawns.Where(p => p.X == x && p.Y == y)) { (p.X, p.Y) = (sx, sy); p.Path.Clear(); }
        foreach (Animal a in zone.Animals.Where(a => a.X == x && a.Y == y)) { (a.X, a.Y) = (sx, sy); a.Path.Clear(); }
        if (zone.ItemAt(x, y) is { } stack)
        {
            zone.RemoveItem(stack);
            Drop(zone, sx, sy, stack.Kind, stack.Count);
        }
    }
}
