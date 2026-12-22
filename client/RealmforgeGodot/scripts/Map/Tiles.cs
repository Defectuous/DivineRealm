using Godot;

namespace Realmforge.Client.Map;

/// <summary>
/// Where each picture sits on the tilesheet (Kenney's 1-Bit Pack, CC0: see
/// assets/kenney-1bit/License.txt). The sheet is a grid of 16×16 tiles, 48 across and
/// 22 down; each tile is named here by its (column, row).
/// </summary>
public static class Tiles
{
    public const int Size = 16;
    public const string SheetPath = "res://assets/kenney-1bit/tiles.png";

    public static readonly Rect2 GrassTuft = At(5, 0);
    public static readonly Rect2 Boulder = At(5, 2);
    public static readonly Rect2 Tree = At(0, 1);
    public static readonly Rect2 TreeRound = At(2, 1);
    public static readonly Rect2 BerryBush = At(20, 5);

    /// <summary>Crop pictures from just sown to ripe.</summary>
    public static readonly Rect2[] Crop = [At(13, 6), At(14, 6), At(15, 6), At(16, 6), At(17, 6)];

    public static readonly Rect2 Wall = At(0, 13);
    public static readonly Rect2 Bed = At(5, 8);
    public static readonly Rect2 Shrine = At(21, 11);

    public static readonly Rect2 Pawn = At(25, 0);
    public static readonly Rect2 Deer = At(27, 7);
    public static readonly Rect2 Wolf = At(31, 7);

    public static readonly Rect2 Food = At(33, 16);
    public static readonly Rect2 Wood = At(43, 3);

    private static Rect2 At(int column, int row) => new(column * Size, row * Size, Size, Size);
}
