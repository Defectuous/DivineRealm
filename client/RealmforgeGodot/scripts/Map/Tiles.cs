using Godot;

namespace Realmforge.Client.Map;

/// <summary>
/// Where each picture sits on the tilesheets: Kenney's Roguelike/RPG pack and Roguelike
/// Characters pack (both CC0: see assets/kenney-roguelike/License.txt). Tiles are 16×16
/// with a 1-pixel gap between them, so tile (column, row) starts at (column × 17, row × 17).
/// The deer and wolf aren't in these packs; Critters draws them.
/// </summary>
public static class Tiles
{
    public const int Size = 16;
    public const string SheetPath = "res://assets/kenney-roguelike/tiles.png";
    public const string CharacterPath = "res://assets/kenney-roguelike/characters.png";

    // Ground
    public static readonly Rect2[] Grass = [At(5, 0), At(5, 1)];
    public static readonly Rect2 Dirt = At(6, 0);
    public static readonly Rect2 Sand = At(8, 0);
    public static readonly Rect2[] Water = [At(0, 0), At(1, 0)];
    public static readonly Rect2 Stone = At(9, 0);
    public static readonly Rect2 Boulder = At(55, 21);

    // Plants
    public static readonly Rect2[] Trees = [At(13, 9), At(16, 9), At(18, 9)];
    public static readonly Rect2 BerryBush = At(24, 9);
    /// <summary>Crop pictures: sprouted, young, grown, ripe.</summary>
    public static readonly Rect2[] Crop = [At(22, 10), At(44, 23), At(44, 24), At(42, 24)];

    // Buildings
    public static readonly Rect2 Wall = At(36, 13);
    public static readonly Rect2 Bed = At(13, 3);
    public static readonly Rect2 ShrineTop = At(50, 10);   // the statue is two tiles tall
    public static readonly Rect2 Shrine = At(50, 11);

    // Things lying on the ground
    public static readonly Rect2 Food = At(54, 15);
    public static readonly Rect2 Wood = At(13, 8);

    /// <summary>Dressed villagers on the characters sheet; each believer gets one by id.</summary>
    public static readonly Rect2[] People =
        [At(0, 5), At(1, 5), At(0, 6), At(1, 6), At(0, 7), At(1, 7), At(0, 8), At(1, 8), At(0, 9), At(1, 9), At(0, 10), At(1, 10)];

    public static Rect2 PersonFor(int pawnId) => People[pawnId % People.Length];

    public static Rect2 At(int column, int row) => new(column * (Size + 1), row * (Size + 1), Size, Size);

    /// <summary>A single tile as its own texture, for icons in the interface.</summary>
    public static AtlasTexture Icon(string sheet, Rect2 tile) =>
        new() { Atlas = GD.Load<Texture2D>(sheet), Region = tile };
}
