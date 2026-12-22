using Realmforge.Sim.Random;

namespace Realmforge.Sim.Zones;

/// <summary>
/// Builds the starting zone from the realm's seed: grassland with patches of rich soil, a
/// pond, a rocky outcrop, woods and berry bushes; the shrine in the middle with the
/// stockpile around it; and the starting package of 8 believers, food, wood and a field.
/// The same seed always gives the same zone.
/// </summary>
public static class ZoneGenerator
{
    public static Zone Generate(ulong seed, long startTick = 0)
    {
        var zone = new Zone { Rng = new Pcg32(seed ^ 0x5A0E_0001UL), Tick = startTick };
        Pcg32 rng = zone.Rng;
        int w = zone.Width, h = zone.Height, size = w * h;
        zone.Terrain = new byte[size];
        zone.Plants = new byte[size];
        zone.Growth = new float[size];
        zone.Structures = new byte[size];
        zone.Farm = new byte[size];
        zone.Stockpile = new byte[size];

        // ---- Terrain from smooth random noise ----
        double[] soil = Noise(rng, w, h, 6), wood = Noise(rng, w, h, 5), rock = Noise(rng, w, h, 4);
        int cx = w / 2, cy = h / 2;
        // The pond: a blob somewhere off-centre.
        int pondX = cx + (rng.Chance(0.5) ? -1 : 1) * rng.Next(9, 15), pondY = cy + rng.Next(-12, 13);
        double pondRadius = rng.Next(3, 6);

        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = zone.Index(x, y);
            double fromCentre = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
            double fromPond = Math.Sqrt((x - pondX) * (x - pondX) + (y - pondY) * (y - pondY)) + soil[i] * 2;
            Terrain t = Terrain.Grass;
            if (soil[i] > 0.58) t = Terrain.Soil;
            if (rock[i] > 0.72 && fromCentre > 12) t = Terrain.Rock;
            if (fromPond < pondRadius + 1.5) t = Terrain.Sand;
            if (fromPond < pondRadius) t = Terrain.Water;
            if (fromCentre < 7) t = soil[i] > 0.5 ? Terrain.Soil : Terrain.Grass; // a clear, safe home
            zone.Terrain[i] = (byte)t;

            if (t is Terrain.Grass or Terrain.Soil && fromCentre >= 8)
            {
                bool forest = wood[i] > 0.6 && rng.Chance(0.55);
                bool lone = rng.Chance(0.03);
                if (forest || lone) zone.Plants[i] = (byte)Plant.Tree;
                else if (rng.Chance(0.008)) { zone.Plants[i] = (byte)Plant.BerryBush; zone.Growth[i] = 1; }
            }
        }

        // ---- The shrine, with the stockpile around it ----
        zone.ShrineX = cx;
        zone.ShrineY = cy;
        zone.Structures[zone.Index(cx, cy)] = (byte)Structure.Shrine;
        for (int y = cy - ZoneRules.StockpileRadius; y <= cy + ZoneRules.StockpileRadius; y++)
        for (int x = cx - ZoneRules.StockpileRadius; x <= cx + ZoneRules.StockpileRadius; x++)
            if (!(x == cx && y == cy)) zone.Stockpile[zone.Index(x, y)] = 1;

        // ---- A starting field next to the stockpile ----
        int fieldX = cx + ZoneRules.StockpileRadius + 2, fieldY = cy - ZoneRules.StartingFarmSize / 2;
        for (int y = fieldY; y < fieldY + ZoneRules.StartingFarmSize; y++)
        for (int x = fieldX; x < fieldX + ZoneRules.StartingFarmSize; x++)
        {
            int i = zone.Index(x, y);
            zone.Terrain[i] = (byte)Terrain.Soil;
            zone.Plants[i] = (byte)Plant.None;
            zone.Farm[i] = 1;
        }

        // ---- Starting goods in the stockpile ----
        var stockTiles = new List<(int X, int Y)>();
        for (int y = cy - 1; y <= cy + 1; y++)
        for (int x = cx - ZoneRules.StockpileRadius; x <= cx + ZoneRules.StockpileRadius; x++)
            if (!(x == cx && y == cy)) stockTiles.Add((x, y));
        int meals = ZoneRules.StartingMeals, tileNo = 0;
        while (meals > 0)
        {
            int n = Math.Min(meals, ZoneRules.StackLimit);
            (int x, int y) = stockTiles[tileNo++];
            zone.AddItem(new ItemStack { X = x, Y = y, Kind = ItemKind.Food, Count = n });
            meals -= n;
        }
        (int wx, int wy) = stockTiles[tileNo];
        zone.AddItem(new ItemStack { X = wx, Y = wy, Kind = ItemKind.Wood, Count = ZoneRules.StartingWood });

        // ---- Believers ----
        var used = new HashSet<string>();
        for (int n = 0; n < ZoneRules.StartingPawns; n++)
        {
            Pawn pawn = NewPawn(zone, used);
            pawn.X = cx - 2 + n % 4;
            pawn.Y = cy + 2 + n / 4;
            zone.Pawns.Add(pawn);
        }
        // The three best fighters guard; the others run from danger.
        foreach (Pawn p in zone.Pawns) p.Priorities[(int)WorkType.Guard] = 0;
        foreach (Pawn p in zone.Pawns.OrderByDescending(p => p.Skill(Skill.Fighting)).ThenBy(p => p.Id).Take(3))
            p.Priorities[(int)WorkType.Guard] = 1;

        // ---- Deer, away from home ----
        for (int n = 0; n < 6; n++) SpawnAtEdgeOrFar(zone, AnimalKind.Deer, nearEdge: false);

        zone.NextRaidTick = startTick + rng.Next(ZoneRules.FirstRaidMinDay, ZoneRules.FirstRaidMaxDay + 1) * (long)ZoneRules.TicksPerDay
                            + rng.Next(ZoneRules.TicksPerDay);
        zone.AddLog("Your first believers gather around the shrine.", LogKind.Good);
        return zone;
    }

    /// <summary>A new believer with a name, an age and random skills (one of them strong).</summary>
    public static Pawn NewPawn(Zone zone, HashSet<string>? usedNames = null)
    {
        Pcg32 rng = zone.Rng;
        usedNames ??= zone.Pawns.Select(p => p.Name).ToHashSet();
        string name;
        int tries = 0;
        do name = Names.All[rng.Next(Names.All.Length)];
        while (!usedNames.Add(name) && ++tries < 50);

        var pawn = new Pawn { Id = zone.NextId++, Name = name, Age = rng.Next(16, 46) };
        for (int s = 0; s < pawn.Skills.Length; s++) pawn.Skills[s] = rng.Next(0, 6);
        pawn.Skills[rng.Next(pawn.Skills.Length)] = rng.Next(6, 11); // everyone is good at something
        pawn.Priorities[(int)WorkType.Guard] = 0;
        return pawn;
    }

    /// <summary>Puts an animal on a walkable tile: on the map's edge, or anywhere far from the shrine.</summary>
    public static Animal? SpawnAtEdgeOrFar(Zone zone, AnimalKind kind, bool nearEdge)
    {
        if (!TryPickSpawnTile(zone, nearEdge, out int x, out int y)) return null;
        var animal = new Animal
        {
            Id = zone.NextId++, Kind = kind, X = x, Y = y,
            Health = kind == AnimalKind.Wolf ? ZoneRules.WolfHealth : ZoneRules.DeerHealth,
        };
        zone.Animals.Add(animal);
        return animal;
    }

    /// <summary>
    /// Picks a random walkable tile on the map's edge, or anywhere far from the shrine.
    /// C# vs Python: "out" parameters are extra return values, like returning a tuple.
    /// </summary>
    public static bool TryPickSpawnTile(Zone zone, bool nearEdge, out int x, out int y)
    {
        Pcg32 rng = zone.Rng;
        for (int attempt = 0; attempt < 200; attempt++)
        {
            if (nearEdge)
            {
                int side = rng.Next(4), along = rng.Next(zone.Width);
                (x, y) = side switch { 0 => (along, 0), 1 => (along, zone.Height - 1), 2 => (0, along), _ => (zone.Width - 1, along) };
            }
            else
            {
                (x, y) = (rng.Next(zone.Width), rng.Next(zone.Height));
                if (Math.Abs(x - zone.ShrineX) + Math.Abs(y - zone.ShrineY) < 14) continue;
            }
            if (zone.Passable(zone.Index(x, y))) return true;
        }
        (x, y) = (0, 0);
        return false;
    }

    /// <summary>
    /// Smooth random values from 0 to 1: random numbers on a coarse grid, blended between
    /// grid points. Gives blobs (woods, soil patches) instead of speckle.
    /// </summary>
    private static double[] Noise(Pcg32 rng, int w, int h, int cells)
    {
        var grid = new double[(cells + 1) * (cells + 1)];
        for (int i = 0; i < grid.Length; i++) grid[i] = rng.NextDouble();
        var result = new double[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            double gx = (double)x / w * cells, gy = (double)y / h * cells;
            int x0 = (int)gx, y0 = (int)gy;
            double fx = Smooth(gx - x0), fy = Smooth(gy - y0);
            double a = grid[y0 * (cells + 1) + x0], b = grid[y0 * (cells + 1) + x0 + 1];
            double c = grid[(y0 + 1) * (cells + 1) + x0], d = grid[(y0 + 1) * (cells + 1) + x0 + 1];
            result[y * w + x] = Lerp(Lerp(a, b, fx), Lerp(c, d, fx), fy);
        }
        return result;
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}

/// <summary>Names for believers.</summary>
public static class Names
{
    public static readonly string[] All =
    [
        "Aria", "Bram", "Cael", "Dara", "Edda", "Finn", "Gwen", "Hale", "Ines", "Jory",
        "Kira", "Lorn", "Mira", "Nils", "Orla", "Pell", "Quin", "Rhea", "Sten", "Tova",
        "Ulla", "Vale", "Wren", "Yara", "Zeke", "Arlo", "Bea", "Corin", "Della", "Emrys",
        "Faye", "Garth", "Hesta", "Ivo", "Juna", "Kael", "Lise", "Marek", "Nessa", "Osric",
        "Petra", "Rook", "Saska", "Tam", "Una", "Vesna", "Wilm", "Ysolde", "Ansel", "Brenna",
        "Cato", "Dunya", "Elric", "Freya", "Gideon", "Hilde", "Isak", "Jessa", "Kester", "Liv",
    ];
}
