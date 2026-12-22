using System.Text.Json.Serialization;
using Realmforge.Sim.Random;

namespace Realmforge.Sim.Zones;

// C# vs Python: an enum is like Python's enum.IntEnum. ": byte" stores each value in one
// byte, so a whole map layer fits in a byte[] (saved compactly as base64 in JSON).

public enum Terrain : byte { Grass, Soil, Sand, Water, Rock }
public enum Plant : byte { None, Tree, BerryBush, Crop }
public enum Structure : byte { None, Wall, Bed, Shrine }
public enum ItemKind : byte { Food, Wood }
public enum Skill { Farming, Building, Hunting, Fighting, Gathering }
public enum WorkType { Guard, Build, Farm, Hunt, Gather, Haul }
public enum AnimalKind { Deer, Wolf }
public enum LogKind { Info, Good, Bad }

/// <summary>
/// One hex of the realm, opened as a tile map: the RimWorld-style colony.
/// The map is stored as flat arrays, one entry per tile: tile (x, y) is index y * Width + x.
/// </summary>
public sealed class Zone
{
    public int Width { get; set; } = ZoneRules.Width;
    public int Height { get; set; } = ZoneRules.Height;

    /// <summary>Zone ticks simulated so far (2 realm minutes each).</summary>
    public long Tick { get; set; }

    // ---- Map layers ----
    public byte[] Terrain { get; set; } = [];
    public byte[] Plants { get; set; } = [];
    /// <summary>Plant growth, 0 to 1. Crops are ripe at 1; bushes have berries at 1.</summary>
    public float[] Growth { get; set; } = [];
    public byte[] Structures { get; set; } = [];
    /// <summary>1 where the player marked a farm field.</summary>
    public byte[] Farm { get; set; } = [];
    /// <summary>1 where hauled goods are stored (around the shrine).</summary>
    public byte[] Stockpile { get; set; } = [];

    public int ShrineX { get; set; }
    public int ShrineY { get; set; }

    // ---- Things on the map ----
    public List<Pawn> Pawns { get; set; } = [];
    public List<Animal> Animals { get; set; } = [];

    /// <summary>Goods on the ground, at most one stack per tile. Add and remove them with AddItem/RemoveItem.</summary>
    public List<ItemStack> Items
    {
        get => _items;
        set { _items = value; _itemByTile = null; }
    }
    private List<ItemStack> _items = [];

    // A lookup from tile to stack, built when first needed (not saved). Without it, finding
    // the goods on a tile meant searching the whole list, thousands of times a tick.
    private Dictionary<int, ItemStack>? _itemByTile;
    public List<Blueprint> Blueprints { get; set; } = [];

    // ---- Events ----
    public long NextRaidTick { get; set; }
    public long RaidEndsTick { get; set; }
    public List<LogEntry> Log { get; set; } = [];

    public Pcg32 Rng { get; set; } = new();
    public int NextId { get; set; } = 1;

    // ---- Helpers (not saved) ----

    public int Index(int x, int y) => y * Width + x;
    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public Terrain TerrainAt(int i) => (Terrain)Terrain[i];
    public Plant PlantAt(int i) => (Plant)Plants[i];
    public Structure StructureAt(int i) => (Structure)Structures[i];

    /// <summary>Can a pawn or animal stand on this tile? Trees and beds can be walked through.</summary>
    public bool Passable(int i)
    {
        Terrain t = TerrainAt(i);
        Structure s = StructureAt(i);
        return t != Zones.Terrain.Water && t != Zones.Terrain.Rock && s != Structure.Wall && s != Structure.Shrine;
    }

    /// <summary>Can crops grow here (for the farm field and sowing)?</summary>
    public bool Farmable(int i) =>
        TerrainAt(i) is Zones.Terrain.Grass or Zones.Terrain.Soil
        && StructureAt(i) == Structure.None
        && PlantAt(i) is Plant.None or Plant.Crop;

    [JsonIgnore] public bool RaidActive => Animals.Any(a => a.Kind == AnimalKind.Wolf && !a.Leaving);

    public ItemStack? ItemAt(int x, int y) => ItemIndex().GetValueOrDefault(Index(x, y));
    public ItemStack? ItemAt(int i) => ItemIndex().GetValueOrDefault(i);

    public void AddItem(ItemStack stack)
    {
        _items.Add(stack);
        ItemIndex()[Index(stack.X, stack.Y)] = stack;
    }

    public void RemoveItem(ItemStack stack)
    {
        _items.Remove(stack);
        ItemIndex().Remove(Index(stack.X, stack.Y));
    }

    private Dictionary<int, ItemStack> ItemIndex()
    {
        if (_itemByTile is null)
        {
            _itemByTile = [];
            foreach (ItemStack s in _items) _itemByTile.TryAdd(Index(s.X, s.Y), s);
        }
        return _itemByTile;
    }

    public int TotalItems(ItemKind kind) => Items.Where(s => s.Kind == kind).Sum(s => s.Count);

    public Blueprint? BlueprintAt(int x, int y) => Blueprints.Find(b => b.X == x && b.Y == y);

    public void AddLog(string text, LogKind kind = LogKind.Info)
    {
        Log.Add(new LogEntry(Tick, text, kind));
        if (Log.Count > ZoneRules.LogLength) Log.RemoveAt(0);
    }
}

/// <summary>A believer you know by name.</summary>
public sealed class Pawn
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int Age { get; set; }
    public int X { get; set; }
    public int Y { get; set; }

    public double Health { get; set; } = ZoneRules.PawnMaxHealth;
    public double Food { get; set; } = 1;
    public double Rest { get; set; } = 1;
    public double Worship { get; set; } = 1;

    /// <summary>Skill levels 0 to 10, indexed by <see cref="Zones.Skill"/>.</summary>
    public int[] Skills { get; set; } = new int[5];

    /// <summary>Work priorities, indexed by <see cref="WorkType"/>: 0 = never, 1 = first, 4 = last.</summary>
    public int[] Priorities { get; set; } = [3, 3, 3, 3, 3, 3];

    public Job? Job { get; set; }
    public List<int> Path { get; set; } = [];

    /// <summary>What the pawn is carrying, if anything.</summary>
    public ItemKind CarryKind { get; set; }
    public int CarryCount { get; set; }

    public int Cooldown { get; set; }

    public int Skill(Skill s) => Skills[(int)s];
    public int Priority(WorkType w) => Priorities[(int)w];
    [JsonIgnore] public bool IsGuard => Priority(WorkType.Guard) > 0;
}

/// <summary>A wild animal: deer to hunt, or a wolf from a raid.</summary>
public sealed class Animal
{
    public int Id { get; set; }
    public AnimalKind Kind { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public double Health { get; set; }
    public List<int> Path { get; set; } = [];
    public int TargetId { get; set; }
    public int Cooldown { get; set; }

    /// <summary>Deer: ticks left running away. Wolves: unused.</summary>
    public int FleeTicks { get; set; }
    public int FleeFromX { get; set; }
    public int FleeFromY { get; set; }

    /// <summary>Wolves: giving up and heading off the map.</summary>
    public bool Leaving { get; set; }

    [JsonIgnore] public double MaxHealth => Kind == AnimalKind.Wolf ? ZoneRules.WolfHealth : ZoneRules.DeerHealth;
}

/// <summary>A pile of goods lying on a tile.</summary>
public sealed class ItemStack
{
    public int X { get; set; }
    public int Y { get; set; }
    public ItemKind Kind { get; set; }
    public int Count { get; set; }
}

/// <summary>A wall or bed the player has ordered, waiting for wood and work.</summary>
public sealed class Blueprint
{
    public int X { get; set; }
    public int Y { get; set; }
    public Structure Kind { get; set; }
    public int WoodDelivered { get; set; }
    public double Progress { get; set; }

    [JsonIgnore] public int WoodNeeded => ZoneRules.WoodFor(Kind) - WoodDelivered;
}

public enum JobKind { Wander, Eat, Sleep, Pray, Sow, Harvest, Chop, PickBerries, Deliver, Construct, Haul, Hunt, Fight, Flee }

/// <summary>What a pawn is doing now. Stage counts the steps of multi-step jobs (fetch, then deliver).</summary>
public sealed class Job
{
    public JobKind Kind { get; set; }
    /// <summary>The tile the job is about (as an index), or -1.</summary>
    public int Target { get; set; } = -1;
    /// <summary>A second tile, e.g. where fetched wood goes, or -1.</summary>
    public int Target2 { get; set; } = -1;
    /// <summary>The animal being hunted or fought, or 0.</summary>
    public int TargetId { get; set; }
    public int Stage { get; set; }
    public double Progress { get; set; }
}

/// <summary>A line in the zone's event log.</summary>
public sealed record LogEntry(long Tick, string Text, LogKind Kind);
