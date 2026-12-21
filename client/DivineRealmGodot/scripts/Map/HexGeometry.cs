using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Map;

/// <summary>
/// Where hexes sit on screen, in "layout units" where a hex's centre-to-corner size is 1.
/// The map view scales layout units to pixels. Matches <see cref="WorldMap"/>'s grid:
/// pointy-top hexes, odd rows shifted half a hex right, directions 0 E, 1 NE, 2 NW, 3 W, 4 SW, 5 SE.
/// </summary>
public static class HexGeometry
{
    private static readonly float Sqrt3 = Mathf.Sqrt(3);

    /// <summary>Offsets from a hex centre to its six corners, starting upper-right (-30°), going clockwise on screen.</summary>
    public static readonly Vector2[] Corners = Enumerable.Range(0, 6)
        .Select(k => Vector2.FromAngle(Mathf.DegToRad(-30 + 60 * k)))
        .ToArray();

    public static Vector2 Center(int width, int index)
    {
        int col = index % width, row = index / width;
        return new Vector2(Sqrt3 * (col + 0.5f * (row & 1)), 1.5f * row);
    }

    /// <summary>
    /// The two corners of the edge facing direction <paramref name="dir"/>. Direction d points
    /// at -60°·d on screen (y grows downward), and its edge spans the corners 30° either side.
    /// </summary>
    public static (Vector2 A, Vector2 B) Edge(int dir) => (Corners[(6 - dir) % 6], Corners[(7 - dir) % 6]);

    /// <summary>The box around the whole grid, in layout units.</summary>
    public static Rect2 Bounds(int width, int height) =>
        new(-Sqrt3 / 2, -1, Sqrt3 * (width + 0.5f), 1.5f * (height - 1) + 2);

    /// <summary>
    /// The hex under a layout-space point, or -1 off the grid. Converts to fractional
    /// "axial" coordinates, rounds to the nearest hex in cube coordinates, then converts
    /// back to the grid's column and row. (See redblobgames.com/grids/hexagons, the
    /// standard reference for hex maths.)
    /// </summary>
    public static int HexAt(int width, int height, Vector2 p)
    {
        float q = (Sqrt3 / 3 * p.X - p.Y / 3), r = 2f / 3 * p.Y;
        float x = q, z = r, y = -x - z;
        float rx = Mathf.Round(x), ry = Mathf.Round(y), rz = Mathf.Round(z);
        float dx = Mathf.Abs(rx - x), dy = Mathf.Abs(ry - y), dz = Mathf.Abs(rz - z);
        if (dx > dy && dx > dz) rx = -ry - rz;
        else if (dy <= dz) rz = -rx - ry;

        int row = (int)rz;
        int col = (int)rx + (row - (row & 1)) / 2;
        return col < 0 || row < 0 || col >= width || row >= height ? -1 : row * width + col;
    }

    /// <summary>
    /// A stable number from a string or int, for per-hex variation that never changes.
    /// (C#'s string.GetHashCode changes every run, unlike what you might expect from Python
    /// with PYTHONHASHSEED fixed.)
    /// </summary>
    public static uint StableHash(int value)
    {
        unchecked
        {
            uint h = (uint)value * 0x9E3779B1u;
            h ^= h >> 15;
            h *= 0x85EBCA77u;
            h ^= h >> 13;
            return h;
        }
    }
}
