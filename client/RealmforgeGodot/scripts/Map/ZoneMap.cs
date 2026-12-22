using Godot;
using Realmforge.Client.Net;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Map;

/// <summary>What a left-click or drag on the map does.</summary>
public enum MapTool { Select, Farm, ClearFarm, Wall, Bed, Remove }

/// <summary>
/// Draws the home zone from the server's ZoneView and turns mouse input into player orders.
///
///   Mouse wheel      zoom in and out around the cursor
///   Right/middle drag  pan
///   Left click       (Select tool) pick a believer
///   Left drag        (other tools) choose a rectangle of tiles for the tool
///
/// The map only shows what the server sent. Between updates (about one a second) it glides
/// pawns and animals towards their new tiles, so they walk instead of jumping.
///
/// C# vs Python: "partial class" lets Godot's code generator add its own half of the class
/// in another file; "override" replaces a method of the base class (Control), like
/// redefining a method in a Python subclass.
/// </summary>
public partial class ZoneMap : Control
{
    private const float MinZoom = 0.5f, MaxZoom = 6f;

    public event Action<MapTool, TileRect>? AreaChosen;
    public event Action<int?>? PawnClicked;

    public MapTool Tool { get; set; } = MapTool.Select;
    public int? SelectedPawn { get; set; }

    private readonly Texture2D _sheet = GD.Load<Texture2D>(Tiles.SheetPath);
    private readonly Font _font = ThemeDB.FallbackFont;
    private ZoneView? _zone;

    private float _zoom = 2f;          // screen pixels per sheet pixel (a tile is 16 × zoom wide)
    private Vector2 _origin;           // where tile (0, 0)'s top-left corner is drawn
    private bool _fitted;
    private bool _panning;
    private Vector2I? _dragStart, _dragEnd;
    private Vector2I? _hover;

    // Where each pawn/animal is drawn right now, in tiles (moves smoothly towards its real tile).
    private readonly Dictionary<int, Vector2> _pawnAt = new();
    private readonly Dictionary<int, Vector2> _animalAt = new();

    private float TileSize => Tiles.Size * _zoom;

    public override void _Ready()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        TextureFilter = TextureFilterEnum.Nearest; // crisp pixel art when enlarged
        Resized += () => { if (!_fitted) FitAll(); };
    }

    /// <summary>Takes the latest map from the server.</summary>
    public void ShowZone(ZoneView zone)
    {
        _zone = zone;
        Forget(_pawnAt, zone.Pawns.Select(p => p.Id));
        Forget(_animalAt, zone.Animals.Select(a => a.Id));
        if (!_fitted) FitAll();
    }

    /// <summary>Zooms so the whole zone fits and centres it.</summary>
    public void FitAll()
    {
        if (_zone is null || Size.X < 10 || Size.Y < 10) return;
        _zoom = Mathf.Clamp(Mathf.Min(Size.X / (_zone.Width * Tiles.Size), Size.Y / (_zone.Height * Tiles.Size)), MinZoom, MaxZoom);
        _origin = (Size - new Vector2(_zone.Width, _zone.Height) * TileSize) / 2;
        _fitted = true;
    }

    /// <summary>Sets the zoom (a tile is 16 × zoom pixels), keeping the middle of the view in place.</summary>
    public void SetZoom(float zoom) => ZoomAt(Size / 2, zoom / _zoom);

    /// <summary>Centres the view on a tile, e.g. the selected believer.</summary>
    public void CenterOn(int x, int y) => _origin = Size / 2 - (new Vector2(x, y) + Vector2.One / 2) * TileSize;

    private static void Forget(Dictionary<int, Vector2> positions, IEnumerable<int> alive)
    {
        var keep = alive.ToHashSet();
        foreach (int id in positions.Keys.Where(id => !keep.Contains(id)).ToList()) positions.Remove(id);
    }

    public override void _Process(double delta)
    {
        if (_zone is null) return;
        foreach (PawnView p in _zone.Pawns) Glide(_pawnAt, p.Id, new Vector2(p.X, p.Y), (float)delta);
        foreach (AnimalView a in _zone.Animals) Glide(_animalAt, a.Id, new Vector2(a.X, a.Y), (float)delta);
        QueueRedraw(); // ask for _Draw again this frame
    }

    /// <summary>Moves a drawn position towards its real tile: quickly when far behind, and snaps if very far.</summary>
    private static void Glide(Dictionary<int, Vector2> positions, int id, Vector2 target, float delta)
    {
        if (!positions.TryGetValue(id, out Vector2 at) || at.DistanceTo(target) > 6) { positions[id] = target; return; }
        float speed = Mathf.Max(3f, at.DistanceTo(target) * 3f); // tiles per second
        positions[id] = at.MoveToward(target, speed * delta);
    }

    // ---------------------------------------------------------------- input

    public override void _GuiInput(InputEvent e)
    {
        if (_zone is null) return;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel:
                ZoomAt(wheel.Position, wheel.ButtonIndex == MouseButton.WheelUp ? 1.15f : 1 / 1.15f);
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Right or MouseButton.Middle } pan:
                _panning = pan.Pressed;
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Left } click:
                Vector2I tile = TileAt(click.Position);
                if (Tool == MapTool.Select)
                {
                    if (click.Pressed) PawnClicked?.Invoke(PawnNear(click.Position));
                }
                else if (click.Pressed && Inside(tile))
                {
                    _dragStart = _dragEnd = tile;
                }
                else if (!click.Pressed && _dragStart is { } start)
                {
                    Vector2I end = Clamp(_dragEnd ?? start);
                    _dragStart = _dragEnd = null;
                    AreaChosen?.Invoke(Tool, new TileRect(
                        Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Max(start.X, end.X), Math.Max(start.Y, end.Y)));
                }
                break;

            case InputEventMouseMotion motion:
                if (_panning) _origin += motion.Relative;
                Vector2I over = TileAt(motion.Position);
                _hover = Inside(over) ? over : null;
                if (_dragStart is not null) _dragEnd = over;
                break;

            default:
                return;
        }
        AcceptEvent(); // the map used this event; don't pass it on
    }

    /// <summary>Cancel a half-finished drag when the tool changes.</summary>
    public void CancelDrag() => _dragStart = _dragEnd = null;

    private void ZoomAt(Vector2 screen, float factor)
    {
        float newZoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
        Vector2 worldPoint = (screen - _origin) / TileSize; // the tile point under the cursor stays put
        _zoom = newZoom;
        _origin = screen - worldPoint * TileSize;
    }

    private Vector2I TileAt(Vector2 screen)
    {
        Vector2 t = (screen - _origin) / TileSize;
        return new Vector2I(Mathf.FloorToInt(t.X), Mathf.FloorToInt(t.Y));
    }

    private bool Inside(Vector2I t) => _zone is { } z && t.X >= 0 && t.Y >= 0 && t.X < z.Width && t.Y < z.Height;
    private Vector2I Clamp(Vector2I t) => new(Math.Clamp(t.X, 0, _zone!.Width - 1), Math.Clamp(t.Y, 0, _zone.Height - 1));

    /// <summary>The believer drawn nearest the click, if one is within about a tile.</summary>
    private int? PawnNear(Vector2 screen)
    {
        Vector2 at = (screen - _origin) / TileSize - Vector2.One / 2;
        int? best = null;
        float bestDistance = 0.9f;
        foreach ((int id, Vector2 pos) in _pawnAt)
        {
            float d = pos.DistanceTo(at);
            if (d < bestDistance) (best, bestDistance) = (id, d);
        }
        return best;
    }

    // ---------------------------------------------------------------- drawing

    // Ground colours by season (grass browns in autumn and is snowy in winter).
    private static Color Ground(Terrain terrain, string season) => (terrain, season) switch
    {
        (Terrain.Grass, "Spring") => new Color("4f7d3a"),
        (Terrain.Grass, "Summer") => new Color("3f6c2c"),
        (Terrain.Grass, "Autumn") => new Color("7d6d33"),
        (Terrain.Grass, _) => new Color("c9d2d6"),
        (Terrain.Soil, "Winter") => new Color("9a8f86"),
        (Terrain.Soil, _) => new Color("6b4a2f"),
        (Terrain.Sand, _) => new Color("c2ad78"),
        (Terrain.Water, "Winter") => new Color("8fb9cf"),
        (Terrain.Water, _) => new Color("2e5d86"),
        _ => new Color("5d5d61"), // rock
    };

    private static readonly Color[] PawnColours =
        [new("f2e6c8"), new("9fd3ff"), new("ffc28a"), new("c9f29a"), new("f5a3c7"), new("d0b8ff"), new("fff08a"), new("9af2df")];

    public override void _Draw()
    {
        if (_zone is not { } z) return;
        float ts = TileSize;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("0d0f14"));

        // Only draw tiles that are on screen.
        Vector2I a = TileAt(Vector2.Zero), b = TileAt(Size);
        int x0 = Math.Max(0, a.X), y0 = Math.Max(0, a.Y), x1 = Math.Min(z.Width - 1, b.X), y1 = Math.Min(z.Height - 1, b.Y);

        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            int i = y * z.Width + x;
            var cell = new Rect2(_origin + new Vector2(x, y) * ts, ts, ts);
            var terrain = (Terrain)z.Terrain[i];
            DrawRect(cell, Ground(terrain, z.Season));

            if (z.Stockpile[i] != 0) DrawRect(cell, new Color(0.55f, 0.62f, 0.8f, 0.22f));
            if (z.Farm[i] != 0) DrawRect(cell.Grow(-ts * 0.06f), new Color(0.95f, 0.85f, 0.35f, 0.5f), filled: false, width: Mathf.Max(1, ts * 0.06f));

            if (terrain == Terrain.Rock) Sprite(Tiles.Boulder, cell, new Color(0.75f, 0.75f, 0.78f));
            else if (terrain == Terrain.Grass && z.Plants[i] == 0 && Hash(x, y) % 7 == 0)
                Sprite(Tiles.GrassTuft, cell, new Color(1, 1, 1, z.Season == "Winter" ? 0.25f : 0.35f));

            DrawPlant((Plant)z.Plants[i], z.Growth[i], cell, x, y, z.Season);

            switch ((Structure)z.Structures[i])
            {
                case Structure.Wall: Sprite(Tiles.Wall, cell); break;
                case Structure.Bed: Sprite(Tiles.Bed, cell); break;
                case Structure.Shrine: Sprite(Tiles.Shrine, cell); break;
            }
        }

        foreach (Blueprint bp in z.Blueprints)
        {
            var cell = Cell(bp.X, bp.Y);
            Sprite(bp.Kind == Structure.Bed ? Tiles.Bed : Tiles.Wall, cell, new Color(0.45f, 0.75f, 1f, 0.45f));
            if (bp.Progress > 0) Bar(cell, (float)Math.Clamp(bp.Progress, 0, 1), new Color("6fb6ff"));
        }

        foreach (ItemStack item in z.Items)
        {
            var cell = Cell(item.X, item.Y);
            Sprite(item.Kind == ItemKind.Food ? Tiles.Food : Tiles.Wood, cell.Grow(-ts * 0.15f));
            if (_zoom >= 2.5f) Text(cell.Position + new Vector2(ts * 0.55f, ts * 0.98f), item.Count.ToString(), 0.3f, Colors.White);
        }

        foreach (AnimalView animal in z.Animals)
        {
            Vector2 at = _animalAt.GetValueOrDefault(animal.Id, new Vector2(animal.X, animal.Y));
            var cell = new Rect2(_origin + at * ts, ts, ts);
            bool wolf = animal.Kind == "Wolf";
            Sprite(wolf ? Tiles.Wolf : Tiles.Deer, cell, wolf ? new Color("c9706a") : new Color("c9a06a"));
            if (animal.Health < 1) Bar(cell, (float)animal.Health, wolf ? new Color("e07a6a") : new Color("7fc47f"));
        }

        foreach (PawnView pawn in z.Pawns)
        {
            Vector2 at = _pawnAt.GetValueOrDefault(pawn.Id, new Vector2(pawn.X, pawn.Y));
            var cell = new Rect2(_origin + at * ts, ts, ts);
            if (pawn.Id == SelectedPawn) DrawRect(cell.Grow(ts * 0.08f), new Color("e3b65b"), filled: false, width: Mathf.Max(1.5f, ts * 0.08f));
            Sprite(Tiles.Pawn, cell, PawnColours[pawn.Id % PawnColours.Length]);
            if (pawn.Health < 1) Bar(cell, (float)pawn.Health, new Color("7fc47f"));
            if (pawn.Id == SelectedPawn || _zoom >= 5f) Text(cell.Position + new Vector2(0, -ts * 0.12f), pawn.Name, 0.28f, new Color(1, 1, 1, 0.9f));
            if (pawn.Activity == "Sleeping") Text(cell.Position + new Vector2(ts * 0.7f, ts * 0.25f), "z", 0.35f, new Color("9fd3ff"));
        }

        // Night falls over everything on the map.
        if (z.Night) DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.02f, 0.03f, 0.14f, 0.42f));

        DrawSelection();
        if (_hover is { } h) DrawRect(Cell(h.X, h.Y), new Color(1, 1, 1, 0.5f), filled: false, width: 1);
        DrawHoverInfo(z);
    }

    private void DrawPlant(Plant plant, byte growth, Rect2 cell, int x, int y, string season)
    {
        float g = growth / 255f;
        switch (plant)
        {
            case Plant.Tree:
                Sprite(Hash(x, y) % 3 == 0 ? Tiles.TreeRound : Tiles.Tree, cell, season == "Winter" ? new Color("cfe8d8") : new Color("4fd07a"));
                break;
            case Plant.BerryBush:
                Sprite(Tiles.BerryBush, cell, new Color("3cb563"));
                if (growth == 255) // ripe: red berries
                    foreach (Vector2 dot in new[] { new Vector2(0.35f, 0.4f), new Vector2(0.62f, 0.35f), new Vector2(0.5f, 0.65f) })
                        DrawCircle(cell.Position + dot * cell.Size, cell.Size.X * 0.07f, new Color("e0453a"));
                break;
            case Plant.Crop:
                int stage = Math.Min(Tiles.Crop.Length - 1, (int)(g * Tiles.Crop.Length));
                Sprite(Tiles.Crop[stage], cell, growth == 255 ? new Color("f0cf4a") : new Color("6fe08a"));
                break;
        }
    }

    /// <summary>The drag rectangle, coloured by tool.</summary>
    private void DrawSelection()
    {
        if (_dragStart is not { } s || _dragEnd is not { } e2) return;
        Vector2I e = Clamp(e2);
        var rect = new Rect2(
            _origin + new Vector2(Math.Min(s.X, e.X), Math.Min(s.Y, e.Y)) * TileSize,
            new Vector2(Math.Abs(s.X - e.X) + 1, Math.Abs(s.Y - e.Y) + 1) * TileSize);
        Color c = Tool switch
        {
            MapTool.Farm => new Color("f0cf4a"),
            MapTool.ClearFarm or MapTool.Remove => new Color("e07a6a"),
            _ => new Color("6fb6ff"),
        };
        DrawRect(rect, c with { A = 0.18f });
        DrawRect(rect, c, filled: false, width: 2);
    }

    /// <summary>A small box in the corner describing the tile under the mouse.</summary>
    private void DrawHoverInfo(ZoneView z)
    {
        if (_hover is not { } h) return;
        int i = h.Y * z.Width + h.X;
        var parts = new List<string> { $"({h.X}, {h.Y})", ((Terrain)z.Terrain[i]).ToString() };
        var plant = (Plant)z.Plants[i];
        if (plant == Plant.Crop) parts.Add(z.Growth[i] == 255 ? "Crop (ripe)" : $"Crop {z.Growth[i] * 100 / 255}%");
        else if (plant == Plant.BerryBush) parts.Add(z.Growth[i] == 255 ? "Berry bush (ripe)" : "Berry bush");
        else if (plant == Plant.Tree) parts.Add("Tree");
        if ((Structure)z.Structures[i] is not Structure.None and var st) parts.Add(st.ToString());
        if (z.Farm[i] != 0) parts.Add("Farmland");
        if (z.Stockpile[i] != 0) parts.Add("Stockpile");
        if (z.Blueprints.FirstOrDefault(bp => bp.X == h.X && bp.Y == h.Y) is { } blueprint)
            parts.Add($"Planned {blueprint.Kind.ToString().ToLower()} ({blueprint.WoodDelivered}/{ZoneRules.WoodFor(blueprint.Kind)} wood)");
        if (z.Items.FirstOrDefault(it => it.X == h.X && it.Y == h.Y) is { } stack) parts.Add($"{stack.Count} {stack.Kind.ToString().ToLower()}");

        string text = string.Join("  ·  ", parts);
        Vector2 size = _font.GetStringSize(text, fontSize: 15);
        var box = new Rect2(new Vector2(10, Size.Y - size.Y - 22), size + new Vector2(16, 10));
        DrawRect(box, new Color(0.06f, 0.07f, 0.1f, 0.85f));
        DrawString(_font, box.Position + new Vector2(8, size.Y + 1), text, fontSize: 15, modulate: new Color("e6e2d6"));
    }

    private Rect2 Cell(int x, int y) => new(_origin + new Vector2(x, y) * TileSize, TileSize, TileSize);

    private void Sprite(Rect2 tile, Rect2 cell, Color? tint = null) =>
        DrawTextureRectRegion(_sheet, cell, tile, tint ?? Colors.White);

    private void Bar(Rect2 cell, float fraction, Color colour)
    {
        var back = new Rect2(cell.Position + new Vector2(cell.Size.X * 0.1f, -cell.Size.Y * 0.08f), cell.Size.X * 0.8f, Mathf.Max(2, cell.Size.Y * 0.09f));
        DrawRect(back, new Color(0, 0, 0, 0.7f));
        DrawRect(back with { Size = back.Size with { X = back.Size.X * Mathf.Clamp(fraction, 0, 1) } }, colour);
    }

    private void Text(Vector2 at, string text, float sizeOfTile, Color colour) =>
        DrawString(_font, at, text, fontSize: Math.Max(8, (int)(TileSize * sizeOfTile)), modulate: colour);

    /// <summary>A fixed scramble of the tile position, so decorations don't flicker between frames.</summary>
    private static int Hash(int x, int y) => (int)(((uint)(x * 73856093) ^ (uint)(y * 19349663)) % 1000);
}
