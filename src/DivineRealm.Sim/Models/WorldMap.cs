namespace DivineRealm.Sim.Models;

/// <summary>What a hex is made of. The biome (grassland, forest...) is stored separately.</summary>
public enum HexTerrain
{
    Ocean,
    Lake,
    Lowland,
    Hills,
    Mountains,
}

/// <summary>
/// The realm's geography: a grid of hexagons ("pointy-top", every odd row shifted half a
/// hex to the right). Each region of the simulation is a group of land hexes.
///
/// The grid is saved as a few strings with one character per hex, row by row, so a map
/// of ~1,000 hexes adds only a few kilobytes to a save. Read hexes through the helper
/// methods, never by poking at the strings.
/// </summary>
public sealed class WorldMap
{
    public required int Width { get; init; }
    public required int Height { get; init; }

    /// <summary>Per hex: '~' ocean, 'o' lake, '.' lowland, 'n' hills, '^' mountains.</summary>
    public required string Terrain { get; init; }

    /// <summary>Per hex: the biome's first letter (G, F, M, D, T, W, C), or '-' for water.</summary>
    public required string Biomes { get; init; }

    /// <summary>
    /// Per hex: which region owns it, as an index into <see cref="Realm.Regions"/> written in
    /// base 62 (0-9, a-z, A-Z), or '-' for water. Regions are never removed, so indexes stay valid.
    /// </summary>
    public required string Owners { get; init; }

    /// <summary>Per hex: the direction a river flows out of it ('0'-'5', see <see cref="Neighbor"/>), or '-'.</summary>
    public required string Rivers { get; init; }

    /// <summary>Per hex: height from '0' (sea level) to '9' (highest peak). Used for shading.</summary>
    public required string Heights { get; init; }

    public int Count => Width * Height;
    public int Index(int col, int row) => row * Width + col;

    public HexTerrain TerrainAt(int i) => TerrainFromChar(Terrain[i]);
    public bool IsLand(int i) => TerrainAt(i) >= HexTerrain.Lowland;
    public Biome? BiomeAt(int i) => BiomeFromChar(Biomes[i]);
    public int OwnerAt(int i) => Owners[i] == '-' ? -1 : Base62.IndexOf(Owners[i]);
    public int FlowAt(int i) => Rivers[i] == '-' ? -1 : Rivers[i] - '0';
    public int HeightAt(int i) => Heights[i] - '0';

    // ---- Character codes ----

    public const string Base62 = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string TerrainChars = "~o.n^"; // in HexTerrain order

    public static char TerrainChar(HexTerrain t) => TerrainChars[(int)t];
    public static HexTerrain TerrainFromChar(char c) => (HexTerrain)TerrainChars.IndexOf(c);

    public static char BiomeChar(Biome? b) => b is null ? '-' : b.Value.ToString()[0];
    public static Biome? BiomeFromChar(char c) => c switch
    {
        'G' => Biome.Grassland,
        'F' => Biome.Forest,
        'M' => Biome.Mountain,
        'D' => Biome.Desert,
        'T' => Biome.Tundra,
        'W' => Biome.Wetland,
        'C' => Biome.Coast,
        _ => null,
    };

    // ---- Hex grid geometry ----

    // The six directions, counter-clockwise from east: 0 E, 1 NE, 2 NW, 3 W, 4 SW, 5 SE.
    // "North" is the top of the map (row 0). Because odd rows are shifted right, the
    // column step depends on whether the row is even or odd.
    // C# vs Python: `static readonly` is a constant computed once, like a module-level
    // tuple. (int, int)[] is a list of tuples.
    private static readonly (int Dc, int Dr)[] EvenRowSteps = [(1, 0), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1)];
    private static readonly (int Dc, int Dr)[] OddRowSteps = [(1, 0), (1, -1), (0, -1), (-1, 0), (0, 1), (1, 1)];

    /// <summary>The hex next to hex <paramref name="index"/> in direction <paramref name="dir"/> (0-5), or -1 off the map.</summary>
    public static int Neighbor(int width, int height, int index, int dir)
    {
        int col = index % width, row = index / width;
        (int dc, int dr) = (row & 1) == 0 ? EvenRowSteps[dir] : OddRowSteps[dir];
        int c = col + dc, r = row + dr;
        return c < 0 || r < 0 || c >= width || r >= height ? -1 : r * width + c;
    }

    public int Neighbor(int index, int dir) => Neighbor(Width, Height, index, dir);

    /// <summary>
    /// Steps between two hexes. Converts to "cube" coordinates, where hex distance is
    /// simply the largest of the three coordinate differences.
    /// </summary>
    public static int Distance(int width, int a, int b)
    {
        (int ax, int az) = Cube(width, a);
        (int bx, int bz) = Cube(width, b);
        int dx = ax - bx, dz = az - bz, dy = -dx - dz;
        return Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
    }

    private static (int X, int Z) Cube(int width, int index)
    {
        int col = index % width, row = index / width;
        return (col - (row - (row & 1)) / 2, row);
    }
}

/// <summary>
/// A summary of a region's geography, worked out once when the map is made, so the
/// simulation can apply terrain effects without reading the map every season.
/// All values are hex counts.
/// </summary>
public sealed record RegionFeatures
{
    public int Hexes { get; init; }
    public int River { get; init; }      // hexes a river flows through
    public int Coast { get; init; }      // hexes touching the ocean
    public int Lake { get; init; }       // hexes touching a lake
    public int Hills { get; init; }
    public int Mountains { get; init; }

    /// <summary>The share (0..1) of the region's hexes that have <paramref name="feature"/>.</summary>
    public double Share(TerrainFeature feature)
    {
        if (Hexes <= 0) return 0;
        int count = feature switch
        {
            TerrainFeature.River => River,
            TerrainFeature.Coast => Coast,
            TerrainFeature.Lake => Lake,
            TerrainFeature.Hills => Hills,
            TerrainFeature.Mountains => Mountains,
            _ => 0,
        };
        return (double)count / Hexes;
    }
}

/// <summary>Geography that gives a region bonuses (see terrainEffects in balance.json).</summary>
public enum TerrainFeature
{
    River,
    Coast,
    Lake,
    Hills,
    Mountains,
}
