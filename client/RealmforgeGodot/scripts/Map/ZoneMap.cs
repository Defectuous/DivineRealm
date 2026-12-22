using Godot;
using Realmforge.Client.Net;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Map;

/// <summary>What a left-click or drag on the map does.</summary>
public enum MapTool { Select, Farm, ClearFarm, Wall, Bed, Remove }

/// <summary>
/// Draws the home zone from the server's ZoneView and turns mouse and keyboard input into
/// selections and player orders. Controls, as in RimWorld:
///
///   W A S D / arrow keys   pan          mouse wheel   zoom around the cursor
///   middle-drag            pan          left click    select a believer or a tile
///   left drag              use the current tool (mark farmland, plan walls...)
///   right click            cancel the current tool, or clear the selection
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
    private const float MinZoom = 1f, MaxZoom = 7f, PanSpeed = 900f;

    public event Action<int?>? PawnClicked;
    public event Action<Vector2I>? TileClicked;
    public event Action<MapTool, TileRect>? AreaChosen;
    public event Action? CancelPressed;

    public MapTool Tool { get; set; } = MapTool.Select;
    public int? SelectedPawn { get; set; }
    public Vector2I? SelectedTile { get; set; }

    private readonly Texture2D _sheet = GD.Load<Texture2D>(Tiles.SheetPath);
    private readonly Texture2D _people = GD.Load<Texture2D>(Tiles.CharacterPath);
    private readonly Font _font = ThemeDB.FallbackFont;
    private ZoneView? _zone;

    private float _zoom = 2f, _zoomTarget = 2f; // screen pixels per sheet pixel (a tile is 16 × zoom wide)
    private Vector2 _zoomAnchor;                 // the screen point that stays put while zooming
    private Vector2 _origin;                     // where tile (0, 0)'s top-left corner is drawn
    private bool _fitted, _panning;
    private Vector2I? _dragStart, _dragEnd, _hover;

    // Where each pawn/animal is drawn right now, in tiles (moves smoothly towards its real
    // tile), and which way it last walked.
    private readonly Dictionary<int, Vector2> _pawnAt = new(), _animalAt = new();
    private readonly Dictionary<int, bool> _pawnLeft = new(), _animalLeft = new();

    private float TileSize => Tiles.Size * _zoom;

    public override void _Ready()
    {
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.Click;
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
        _zoom = _zoomTarget = Mathf.Clamp(Mathf.Min(Size.X / (_zone.Width * Tiles.Size), Size.Y / (_zone.Height * Tiles.Size)), MinZoom, MaxZoom);
        _origin = (Size - new Vector2(_zone.Width, _zone.Height) * TileSize) / 2;
        _fitted = true;
    }

    /// <summary>Sets the zoom (a tile is 16 × zoom pixels), keeping the middle of the view in place.</summary>
    public void SetZoom(float zoom)
    {
        _zoomAnchor = Size / 2;
        _zoomTarget = Mathf.Clamp(zoom, MinZoom, MaxZoom);
        ApplyZoom(_zoomTarget);
    }

    /// <summary>Centres the view on a tile, e.g. the selected believer.</summary>
    public void CenterOn(int x, int y) => _origin = Size / 2 - (new Vector2(x, y) + Vector2.One / 2) * TileSize;

    /// <summary>Cancel a half-finished drag when the tool changes.</summary>
    public void CancelDrag() => _dragStart = _dragEnd = null;

    private static void Forget(Dictionary<int, Vector2> positions, IEnumerable<int> alive)
    {
        var keep = alive.ToHashSet();
        foreach (int id in positions.Keys.Where(id => !keep.Contains(id)).ToList()) positions.Remove(id);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        PanWithKeys(dt);
        if (!Mathf.IsEqualApprox(_zoom, _zoomTarget))
            ApplyZoom(Mathf.Abs(_zoom - _zoomTarget) < 0.01f ? _zoomTarget : Mathf.Lerp(_zoom, _zoomTarget, 1 - Mathf.Exp(-14 * dt)));

        if (_zone is not null)
        {
            foreach (PawnView p in _zone.Pawns) Glide(_pawnAt, _pawnLeft, p.Id, new Vector2(p.X, p.Y), dt);
            foreach (AnimalView a in _zone.Animals) Glide(_animalAt, _animalLeft, a.Id, new Vector2(a.X, a.Y), dt);
        }
        QueueRedraw(); // ask for _Draw again this frame
    }

    private void PanWithKeys(float dt)
    {
        // Don't steal keys while the player types somewhere.
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        var move = Vector2.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) move.Y += 1;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) move.Y -= 1;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) move.X += 1;
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) move.X -= 1;
        if (move != Vector2.Zero) _origin += move.Normalized() * PanSpeed * dt;
    }

    /// <summary>Moves a drawn position towards its real tile: quickly when far behind, and snaps if very far.</summary>
    private static void Glide(Dictionary<int, Vector2> positions, Dictionary<int, bool> facingLeft, int id, Vector2 target, float delta)
    {
        if (!positions.TryGetValue(id, out Vector2 at) || at.DistanceTo(target) > 6) { positions[id] = target; return; }
        if (Mathf.Abs(target.X - at.X) > 0.05f) facingLeft[id] = target.X < at.X;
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
                _zoomAnchor = wheel.Position;
                _zoomTarget = Mathf.Clamp(_zoomTarget * (wheel.ButtonIndex == MouseButton.WheelUp ? 1.2f : 1 / 1.2f), MinZoom, MaxZoom);
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Middle } pan:
                _panning = pan.Pressed;
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }:
                CancelDrag();
                CancelPressed?.Invoke();
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Left } click:
                GrabFocus();
                Vector2I tile = TileAt(click.Position);
                if (Tool == MapTool.Select)
                {
                    if (!click.Pressed) break;
                    if (PawnNear(click.Position) is { } pawn) PawnClicked?.Invoke(pawn);
                    else if (Inside(tile)) TileClicked?.Invoke(tile);
                    else PawnClicked?.Invoke(null);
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

    private void ApplyZoom(float newZoom)
    {
        Vector2 worldPoint = (_zoomAnchor - _origin) / TileSize; // the point under the anchor stays put
        _zoom = newZoom;
        _origin = _zoomAnchor - worldPoint * TileSize;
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
        float bestDistance = 0.8f;
        foreach ((int id, Vector2 pos) in _pawnAt)
        {
            float d = pos.DistanceTo(at);
            if (d < bestDistance) (best, bestDistance) = (id, d);
        }
        return best;
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Colour wash for plants and grass by season (autumn turns golden, winter pale).</summary>
    private static Color SeasonTint(string season) => season switch
    {
        "Summer" => new Color(0.95f, 1f, 0.88f),
        "Autumn" => new Color(1.12f, 0.92f, 0.55f),
        "Winter" => new Color(0.85f, 0.92f, 1.05f),
        _ => Colors.White,
    };

    public override void _Draw()
    {
        if (_zone is not { } z) return;
        float ts = TileSize;
        bool winter = z.Season == "Winter";
        Color tint = SeasonTint(z.Season);
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("10131a"));

        // Only draw tiles that are on screen (plus one row below, for the tall statue).
        Vector2I a = TileAt(Vector2.Zero), b = TileAt(Size);
        int x0 = Math.Max(0, a.X), y0 = Math.Max(0, a.Y), x1 = Math.Min(z.Width - 1, b.X), y1 = Math.Min(z.Height - 1, b.Y + 1);

        // Ground layer.
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            int i = y * z.Width + x;
            Rect2 cell = Cell(x, y);
            switch ((Terrain)z.Terrain[i])
            {
                case Terrain.Grass:
                    Sprite(Tiles.Grass[Hash(x, y) % 2], cell, tint);
                    if (winter) DrawRect(cell, new Color(1, 1, 1, 0.55f)); // snow
                    break;
                case Terrain.Soil:
                    Sprite(Tiles.Dirt, cell);
                    if (winter) DrawRect(cell, new Color(1, 1, 1, 0.3f));
                    break;
                case Terrain.Sand: Sprite(Tiles.Sand, cell); break;
                case Terrain.Water:
                    Sprite(Tiles.Water[Hash(x, y) % 2], cell);
                    if (winter) DrawRect(cell, new Color(0.9f, 0.96f, 1, 0.5f)); // ice
                    break;
                default:
                    Sprite(Tiles.Stone, cell, new Color(0.85f, 0.85f, 0.88f));
                    if (Hash(x, y) % 3 == 0) Sprite(Tiles.Boulder, cell);
                    break;
            }
            if (z.Farm[i] != 0) // tilled soil: dirt with furrows
            {
                Sprite(Tiles.Dirt, cell, new Color(0.85f, 0.78f, 0.72f));
                for (int f = 1; f <= 3; f++)
                    DrawLine(cell.Position + new Vector2(ts * 0.1f, ts * f / 4f), cell.Position + new Vector2(ts * 0.9f, ts * f / 4f), new Color(0.25f, 0.15f, 0.08f, 0.35f), Mathf.Max(1, _zoom * 0.6f));
            }
        }

        DrawZoneEdges(z, z.Stockpile, new Color(0.75f, 0.8f, 1f, 0.55f), new Color(0.75f, 0.8f, 1f, 0.08f), x0, y0, x1, y1);
        DrawZoneEdges(z, z.Farm, new Color(0.7f, 1f, 0.45f, 0.6f), null, x0, y0, x1, y1);

        // Things standing on the ground, top rows first so lower ones overlap them.
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            int i = y * z.Width + x;
            Rect2 cell = Cell(x, y);
            DrawPlant((Plant)z.Plants[i], z.Growth[i], cell, x, y, tint, winter);
            switch ((Structure)z.Structures[i])
            {
                case Structure.Wall: Sprite(Tiles.Wall, cell); break;
                case Structure.Bed: Sprite(Tiles.Bed, cell); break;
                case Structure.Shrine:
                    Sprite(Tiles.ShrineTop, Cell(x, y - 1));
                    Sprite(Tiles.Shrine, cell);
                    break;
            }
        }

        foreach (Blueprint bp in z.Blueprints)
        {
            Rect2 cell = Cell(bp.X, bp.Y);
            Sprite(bp.Kind == Structure.Bed ? Tiles.Bed : Tiles.Wall, cell, new Color(0.55f, 0.8f, 1f, 0.5f));
            DrawRect(cell.Grow(-1), new Color(0.55f, 0.8f, 1f, 0.6f), filled: false, width: 1);
            if (bp.Progress > 0) Bar(cell, (float)Math.Clamp(bp.Progress, 0, 1), new Color("6fb6ff"));
        }

        foreach (ItemStack item in z.Items)
        {
            Rect2 cell = Cell(item.X, item.Y);
            Sprite(item.Kind == ItemKind.Food ? Tiles.Food : Tiles.Wood, cell.Grow(-ts * 0.08f));
            if (_zoom >= 2.4f) Label(cell.Position + new Vector2(ts * 0.5f, ts * 1.02f), item.Count.ToString(), 0.26f, Colors.White, centred: true);
        }

        foreach (AnimalView animal in z.Animals)
        {
            Vector2 at = _animalAt.GetValueOrDefault(animal.Id, new Vector2(animal.X, animal.Y));
            Rect2 cell = new(_origin + at * ts, ts, ts);
            Shadow(cell);
            Texture2D critter = animal.Kind == "Wolf" ? Critters.Wolf : Critters.Deer;
            Flip(critter, new Rect2(Vector2.Zero, critter.GetSize()), cell, _animalLeft.GetValueOrDefault(animal.Id));
            if (animal.Health < 1) Bar(cell, (float)animal.Health, animal.Kind == "Wolf" ? new Color("e07a6a") : new Color("7fc47f"));
        }

        foreach (PawnView pawn in z.Pawns)
        {
            Vector2 at = _pawnAt.GetValueOrDefault(pawn.Id, new Vector2(pawn.X, pawn.Y));
            Rect2 cell = new(_origin + at * ts, ts, ts);
            Shadow(cell);
            Flip(_people, Tiles.PersonFor(pawn.Id), cell, _pawnLeft.GetValueOrDefault(pawn.Id));
            if (pawn.Id == SelectedPawn) Brackets(cell, new Color("f0d070"));
            if (pawn.Health < 1) Bar(cell, (float)pawn.Health, new Color("7fc47f"));
            if (pawn.Activity == "Sleeping") Label(cell.Position + new Vector2(ts * 0.8f, ts * 0.15f), "z", 0.4f, new Color("bfe3ff"));
            if (_zoom >= 2.2f || pawn.Id == SelectedPawn)
                Label(cell.Position + new Vector2(ts * 0.5f, ts * 1.22f), pawn.Name, 0.24f, Colors.White, centred: true);
        }

        DrawDarkness(z.Hour);
        DrawSelection();
        if (SelectedTile is { } st) Brackets(Cell(st.X, st.Y), new Color("f0d070"));
        if (_hover is { } h && Tool != MapTool.Select) DrawRect(Cell(h.X, h.Y), new Color(1, 1, 1, 0.6f), filled: false, width: 1);
    }

    private void DrawPlant(Plant plant, byte growth, Rect2 cell, int x, int y, Color tint, bool winter)
    {
        switch (plant)
        {
            case Plant.Tree:
                Sprite(Tiles.Trees[Hash(x, y) % Tiles.Trees.Length], cell, tint);
                if (winter) // a cap of snow
                    DrawRect(new Rect2(cell.Position + new Vector2(cell.Size.X * 0.25f, cell.Size.Y * 0.06f), cell.Size.X * 0.5f, cell.Size.Y * 0.16f), new Color(1, 1, 1, 0.75f));
                break;
            case Plant.BerryBush:
                // Unripe bushes are drawn greener, so the orange berries only stand out when ripe.
                Sprite(Tiles.BerryBush, cell, growth == 255 ? Colors.White : new Color(0.55f, 0.8f, 0.5f) * tint);
                break;
            case Plant.Crop:
                float g = growth / 255f;
                if (g < 0.1f) break; // just sown: bare tilled soil
                Rect2 picture = growth == 255 ? Tiles.Crop[3] : g < 0.4f ? Tiles.Crop[0] : g < 0.7f ? Tiles.Crop[1] : Tiles.Crop[2];
                Sprite(picture, cell);
                break;
        }
    }

    /// <summary>Outlines a zone (farmland, stockpile) along its border, RimWorld-style.</summary>
    private void DrawZoneEdges(ZoneView z, byte[] layer, Color edge, Color? fill, int x0, int y0, int x1, int y1)
    {
        float w = Mathf.Max(1, _zoom * 0.75f);
        bool In(int xx, int yy) => xx >= 0 && yy >= 0 && xx < z.Width && yy < z.Height && layer[yy * z.Width + xx] != 0;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            if (!In(x, y)) continue;
            Rect2 c = Cell(x, y);
            if (fill is { } f) DrawRect(c, f);
            if (!In(x, y - 1)) DrawLine(c.Position, c.Position + new Vector2(c.Size.X, 0), edge, w);
            if (!In(x, y + 1)) DrawLine(c.Position + new Vector2(0, c.Size.Y), c.End, edge, w);
            if (!In(x - 1, y)) DrawLine(c.Position, c.Position + new Vector2(0, c.Size.Y), edge, w);
            if (!In(x + 1, y)) DrawLine(c.Position + new Vector2(c.Size.X, 0), c.End, edge, w);
        }
    }

    /// <summary>Night shade that fades in at dusk (20:00–22:00) and out at dawn (06:00–08:00).</summary>
    private void DrawDarkness(int hour)
    {
        float dark = hour switch { >= 22 or < 6 => 1f, 20 => 0.35f, 21 => 0.7f, 6 => 0.6f, 7 => 0.25f, _ => 0f };
        if (dark > 0) DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.03f, 0.05f, 0.18f, 0.45f * dark));
    }

    /// <summary>The drag rectangle, coloured by tool, with its size.</summary>
    private void DrawSelection()
    {
        if (_dragStart is not { } s || _dragEnd is not { } e2) return;
        Vector2I e = Clamp(e2);
        var rect = new Rect2(
            _origin + new Vector2(Math.Min(s.X, e.X), Math.Min(s.Y, e.Y)) * TileSize,
            new Vector2(Math.Abs(s.X - e.X) + 1, Math.Abs(s.Y - e.Y) + 1) * TileSize);
        Color c = Tool switch
        {
            MapTool.Farm => new Color("a8e070"),
            MapTool.ClearFarm or MapTool.Remove => new Color("e07a6a"),
            _ => new Color("6fb6ff"),
        };
        DrawRect(rect, c with { A = 0.2f });
        DrawRect(rect, c, filled: false, width: 2);
        DrawString(_font, rect.End + new Vector2(6, 0), $"{Math.Abs(s.X - e.X) + 1} × {Math.Abs(s.Y - e.Y) + 1}", fontSize: 16, modulate: c);
    }

    private Rect2 Cell(int x, int y) => new(_origin + new Vector2(x, y) * TileSize, TileSize, TileSize);

    private void Sprite(Rect2 tile, Rect2 cell, Color? tint = null) =>
        DrawTextureRectRegion(_sheet, cell, tile, tint ?? Colors.White);

    /// <summary>Draws part of a texture into a cell, mirrored when the creature faces left.</summary>
    private void Flip(Texture2D texture, Rect2 region, Rect2 cell, bool left)
    {
        if (!left) { DrawTextureRectRegion(texture, cell, region); return; }
        // Mirror by drawing through a transform that flips x around the cell's right edge.
        DrawSetTransform(cell.Position + new Vector2(cell.Size.X, 0), 0, new Vector2(-1, 1));
        DrawTextureRectRegion(texture, new Rect2(Vector2.Zero, cell.Size), region);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    /// <summary>A soft flat ellipse under a creature's feet.</summary>
    private void Shadow(Rect2 cell)
    {
        Vector2 feet = cell.Position + new Vector2(cell.Size.X / 2, cell.Size.Y * 0.92f);
        DrawSetTransform(feet, 0, new Vector2(1, 0.35f)); // squash a circle into an ellipse
        DrawCircle(Vector2.Zero, cell.Size.X * 0.36f, new Color(0, 0, 0, 0.28f));
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    /// <summary>Selection corners around a tile, like RimWorld's.</summary>
    private void Brackets(Rect2 cell, Color colour)
    {
        Rect2 r = cell.Grow(TileSize * 0.08f);
        float l = r.Size.X * 0.3f, w = Mathf.Max(1.5f, _zoom * 0.6f);
        Vector2[] corners = [r.Position, r.Position + new Vector2(r.Size.X, 0), r.End, r.Position + new Vector2(0, r.Size.Y)];
        Vector2[] dirs = [new(1, 1), new(-1, 1), new(-1, -1), new(1, -1)];
        for (int k = 0; k < 4; k++)
        {
            DrawLine(corners[k], corners[k] + new Vector2(dirs[k].X * l, 0), colour, w);
            DrawLine(corners[k], corners[k] + new Vector2(0, dirs[k].Y * l), colour, w);
        }
    }

    private void Bar(Rect2 cell, float fraction, Color colour)
    {
        var back = new Rect2(cell.Position + new Vector2(cell.Size.X * 0.1f, -cell.Size.Y * 0.1f), cell.Size.X * 0.8f, Mathf.Max(2, cell.Size.Y * 0.09f));
        DrawRect(back, new Color(0, 0, 0, 0.7f));
        DrawRect(back with { Size = back.Size with { X = back.Size.X * Mathf.Clamp(fraction, 0, 1) } }, colour);
    }

    /// <summary>Text with a dark shadow so it reads on any ground.</summary>
    private void Label(Vector2 at, string text, float sizeOfTile, Color colour, bool centred = false)
    {
        int size = Math.Clamp((int)(TileSize * sizeOfTile), 10, 18);
        if (centred) at.X -= _font.GetStringSize(text, fontSize: size).X / 2;
        DrawString(_font, at + new Vector2(1, 1), text, fontSize: size, modulate: new Color(0, 0, 0, 0.8f));
        DrawString(_font, at, text, fontSize: size, modulate: colour);
    }

    /// <summary>A fixed scramble of the tile position, so decorations don't flicker between frames.</summary>
    private static int Hash(int x, int y) => (int)(((uint)(x * 73856093) ^ (uint)(y * 19349663)) % 1000);
}
