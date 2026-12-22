using Realmforge.Sim.Time;

namespace Realmforge.Sim.Zones;

/// <summary>
/// What a player is shown of their zone: everything on the map, but not the zone's random
/// generator state or the time of the next raid (with those, a client could foretell the
/// future). The server builds it; the client reads it. Map layers are byte arrays, sent
/// compactly as base64 text.
/// </summary>
public sealed record ZoneView(
    int Width,
    int Height,
    long Tick,
    string Season,
    int Hour,
    bool Night,
    bool Raid,
    int ShrineX,
    int ShrineY,
    byte[] Terrain,
    byte[] Plants,
    /// <summary>Plant growth as 0 to 255 (255 = ripe).</summary>
    byte[] Growth,
    byte[] Structures,
    byte[] Farm,
    byte[] Stockpile,
    List<PawnView> Pawns,
    List<AnimalView> Animals,
    List<ItemStack> Items,
    List<Blueprint> Blueprints,
    List<LogEntry> Log,
    int Food,
    int Wood)
{
    public static ZoneView From(Zone zone)
    {
        var growth = new byte[zone.Growth.Length];
        for (int i = 0; i < growth.Length; i++) growth[i] = (byte)Math.Round(Math.Clamp(zone.Growth[i], 0, 1) * 255);

        return new ZoneView(
            zone.Width, zone.Height, zone.Tick,
            ZoneSim.SeasonAt(zone.Tick).ToString(),
            (int)(zone.Tick % ZoneRules.TicksPerDay / ZoneRules.TicksPerHour),
            ZoneRules.IsNight(zone.Tick),
            zone.RaidActive,
            zone.ShrineX, zone.ShrineY,
            zone.Terrain, zone.Plants, growth, zone.Structures, zone.Farm, zone.Stockpile,
            zone.Pawns.Select(PawnView.From).ToList(),
            zone.Animals.Select(a => new AnimalView(a.Id, a.Kind.ToString(), a.X, a.Y, a.Health / a.MaxHealth, a.Leaving)).ToList(),
            zone.Items,
            zone.Blueprints,
            zone.Log,
            zone.TotalItems(ItemKind.Food),
            zone.TotalItems(ItemKind.Wood));
    }
}

public sealed record PawnView(
    int Id,
    string Name,
    int Age,
    int X,
    int Y,
    double Health,
    double Food,
    double Rest,
    double Worship,
    int[] Skills,
    int[] Priorities,
    string Activity,
    int? CarryCount,
    string? CarryKind)
{
    public static PawnView From(Pawn p) => new(
        p.Id, p.Name, p.Age, p.X, p.Y,
        p.Health / ZoneRules.PawnMaxHealth, p.Food, p.Rest, p.Worship,
        p.Skills, p.Priorities,
        Describe(p.Job),
        p.CarryCount > 0 ? p.CarryCount : null,
        p.CarryCount > 0 ? p.CarryKind.ToString() : null);

    /// <summary>A few words on what the pawn is doing, for the pawn list.</summary>
    public static string Describe(Job? job) => job?.Kind switch
    {
        null => "Idle",
        JobKind.Wander => "Wandering",
        JobKind.Eat => "Eating",
        JobKind.Sleep => "Sleeping",
        JobKind.Pray => "Praying",
        JobKind.Sow => "Sowing",
        JobKind.Harvest => "Harvesting",
        JobKind.Chop => "Chopping wood",
        JobKind.PickBerries => "Picking berries",
        JobKind.Deliver => "Fetching wood",
        JobKind.Construct => "Building",
        JobKind.Haul => "Hauling",
        JobKind.Hunt => "Hunting",
        JobKind.Fight => "Fighting",
        JobKind.Flee => "Taking shelter",
        _ => job.Kind.ToString(),
    };
}

public sealed record AnimalView(int Id, string Kind, int X, int Y, double Health, bool Leaving);
