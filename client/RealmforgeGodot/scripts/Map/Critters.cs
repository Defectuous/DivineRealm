using Godot;

namespace Realmforge.Client.Map;

/// <summary>
/// Pixel art for the animals, drawn from text so it needs no image files. Each picture is
/// 16 rows of 16 characters; each character is one pixel ('.' is see-through). A dark
/// outline is added around the shape so animals stand out on grass.
/// </summary>
public static class Critters
{
    private static readonly string[] DeerArt =
    [
        "..........d.d...",
        "..........ddd.d.",
        "...........ddd..",
        "...........bbb..",
        "..........bbkbb.",
        "...........bbbbd",
        "..w.......bb....",
        "..bbbbbbbbbb....",
        ".bbbbbbbbbbb....",
        ".bbbbbbbbbbb....",
        "..lllllllll.....",
        "..b.b....b.b....",
        "..b.b....b.b....",
        "..b.b....b.b....",
        "..d.d....d.d....",
        "................",
    ];

    private static readonly string[] WolfArt =
    [
        "................",
        "................",
        "............g.g.",
        "............ggg.",
        "...........ggkgg",
        "g..........ggggk",
        ".g.gggggggggggh.",
        "..gggggggggggh..",
        "..ggggggggggg...",
        "..hhhhhhhhhh....",
        "..g.g.....g.g...",
        "..g.g.....g.g...",
        "..g.g.....g.g...",
        "..k.k.....k.k...",
        "................",
        "................",
    ];

    private static readonly Dictionary<char, Color> Palette = new()
    {
        ['b'] = new Color("9a6436"), ['l'] = new Color("d8b07a"), ['d'] = new Color("4e3220"),
        ['w'] = new Color("f0e6d2"), ['k'] = new Color("1c1612"),
        ['g'] = new Color("85878f"), ['h'] = new Color("c6c8ce"),
    };

    public static readonly Texture2D Deer = Make(DeerArt);
    public static readonly Texture2D Wolf = Make(WolfArt);

    private static Texture2D Make(string[] art)
    {
        var image = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16 && x < art[y].Length; x++)
                if (Palette.TryGetValue(art[y][x], out Color c)) image.SetPixel(x, y, c);

        // Outline: any empty pixel next to a filled one becomes a soft dark edge.
        var outline = new List<Vector2I>();
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                if (image.GetPixel(x, y).A == 0 && Neighbours(x, y).Any(n => image.GetPixel(n.X, n.Y).A > 0.9f))
                    outline.Add(new Vector2I(x, y));
        foreach (Vector2I p in outline) image.SetPixel(p.X, p.Y, new Color(0.08f, 0.06f, 0.05f, 0.55f));

        return ImageTexture.CreateFromImage(image);
    }

    private static IEnumerable<Vector2I> Neighbours(int x, int y)
    {
        if (x > 0) yield return new(x - 1, y);
        if (x < 15) yield return new(x + 1, y);
        if (y > 0) yield return new(x, y - 1);
        if (y < 15) yield return new(x, y + 1);
    }
}
