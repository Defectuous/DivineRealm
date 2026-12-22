namespace Realmforge.Sim.Zones;

/// <summary>
/// What the player can do on the zone map. Each action checks its own rules and returns
/// how many tiles it changed (0 means nothing was allowed), so a bad request from a client
/// can never break the realm.
/// </summary>
public static class ZoneActions
{
    /// <summary>Marks (or unmarks) a rectangle of tiles as farm field. Only tiles crops can grow on are marked.</summary>
    public static int SetFarm(Zone zone, int x0, int y0, int x1, int y1, bool farm)
    {
        int changed = 0;
        foreach (int i in Rect(zone, x0, y0, x1, y1))
        {
            if (farm && (!zone.Farmable(i) || zone.Stockpile[i] == 1 || zone.PlantAt(i) == Plant.Tree)) continue;
            byte value = farm ? (byte)1 : (byte)0;
            if (zone.Farm[i] == value) continue;
            zone.Farm[i] = value;
            changed++;
        }
        return changed;
    }

    /// <summary>Orders walls or beds on a rectangle of tiles. Pawns then fetch wood and build them.</summary>
    public static int PlaceBlueprints(Zone zone, Structure kind, int x0, int y0, int x1, int y1)
    {
        if (kind is not (Structure.Wall or Structure.Bed)) return 0;
        int placed = 0;
        foreach (int i in Rect(zone, x0, y0, x1, y1))
        {
            int x = i % zone.Width, y = i / zone.Width;
            if (!zone.Passable(i) || zone.StructureAt(i) != Structure.None || zone.BlueprintAt(x, y) is not null) continue;
            if (zone.PlantAt(i) == Plant.Tree) continue; // chop it first
            zone.Blueprints.Add(new Blueprint { X = x, Y = y, Kind = kind });
            zone.Farm[i] = 0;
            if (zone.PlantAt(i) == Plant.Crop) { zone.Plants[i] = (byte)Plant.None; zone.Growth[i] = 0; }
            placed++;
        }
        return placed;
    }

    /// <summary>
    /// Clears a rectangle: cancels blueprints (their delivered wood is dropped back) and
    /// tears down walls and beds (half their wood is recovered). The shrine stays.
    /// </summary>
    public static int Remove(Zone zone, int x0, int y0, int x1, int y1)
    {
        int removed = 0;
        foreach (int i in Rect(zone, x0, y0, x1, y1))
        {
            int x = i % zone.Width, y = i / zone.Width;
            if (zone.BlueprintAt(x, y) is { } bp)
            {
                zone.Blueprints.Remove(bp);
                if (bp.WoodDelivered > 0) ZoneSim.Drop(zone, x, y, ItemKind.Wood, bp.WoodDelivered);
                removed++;
            }
            Structure s = zone.StructureAt(i);
            if (s is Structure.Wall or Structure.Bed)
            {
                zone.Structures[i] = (byte)Structure.None;
                ZoneSim.Drop(zone, x, y, ItemKind.Wood, ZoneRules.WoodFor(s) / 2);
                removed++;
            }
        }
        return removed;
    }

    /// <summary>Sets one pawn's priority (0 = never, 1 to 4) for one kind of work.</summary>
    public static bool SetPriority(Zone zone, int pawnId, WorkType work, int priority)
    {
        if (priority is < 0 or > 4 || !Enum.IsDefined(work)) return false;
        Pawn? pawn = zone.Pawns.Find(p => p.Id == pawnId);
        if (pawn is null) return false;
        pawn.Priorities[(int)work] = priority;
        return true;
    }

    /// <summary>The tiles of a rectangle (corners in any order), clipped to the map.</summary>
    private static IEnumerable<int> Rect(Zone zone, int x0, int y0, int x1, int y1)
    {
        (int left, int right) = (Math.Max(0, Math.Min(x0, x1)), Math.Min(zone.Width - 1, Math.Max(x0, x1)));
        (int top, int bottom) = (Math.Max(0, Math.Min(y0, y1)), Math.Min(zone.Height - 1, Math.Max(y0, y1)));
        // A rectangle bigger than the map is clipped, so no request can make this loop long.
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
            yield return zone.Index(x, y);
    }
}
