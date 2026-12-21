using DivineRealm.Client.Ui;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Map;

/// <summary>
/// Draws the realm: regions as biome-coloured blobs joined by their borders, and
/// settlements as markers on them. Click a region or settlement to select it.
/// </summary>
public partial class MapView : Control
{
    /// <summary>Raised when the player clicks a settlement (its id) or a region (its id).</summary>
    public event Action<string>? SettlementClicked;
    public event Action<string>? RegionClicked;

    /// <summary>Raised on right-click while placing a card (Esc is handled by Main).</summary>
    public event Action? PlacementCancelled;

    /// <summary>The selected region or settlement id, drawn highlighted.</summary>
    public string? SelectedId { get; set; }

    /// <summary>
    /// While a card is being placed: which kind of target clicks should pick (regions or
    /// settlements), and the hint shown on the map. None = normal selection.
    /// </summary>
    public PlacementTarget Placement { get; private set; }
    private string _placementHint = "";

    public void BeginPlacement(PlacementTarget target, string hint)
    {
        Placement = target;
        _placementHint = hint;
        QueueRedraw();
    }

    public void EndPlacement()
    {
        Placement = PlacementTarget.None;
        QueueRedraw();
    }

    private readonly GameSession _session;
    private MapLayout _baseLayout;   // as computed
    private MapLayout _layout;       // turned to suit the view's shape
    private int _layoutRegionCount;
    private Vector2 _layoutForSize;  // the view size _layout was turned for
    private string? _hoverId;

    // Layout units → screen pixels, recomputed whenever the view is drawn.
    private Vector2 _offset;
    private float _scale = 1;

    public MapView(GameSession session)
    {
        _session = session;
        _baseLayout = _layout = MapLayout.Compute(session.Realm);
        _layoutRegionCount = session.Realm.Regions.Count;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        session.Changed += QueueRedraw;   // QueueRedraw asks Godot to call _Draw next frame
        Resized += QueueRedraw;
    }

    // ================================================================ Drawing

    public override void _Draw()
    {
        Realm realm = _session.Realm;
        if (realm.Regions.Count != _layoutRegionCount) // regions never change today, but be safe
        {
            _baseLayout = MapLayout.Compute(realm);
            _layoutRegionCount = realm.Regions.Count;
            _layoutForSize = Vector2.Zero;
        }
        if (_layoutForSize != Size) ChooseRotation();
        FitToView();

        Font font = GetThemeDefaultFont();

        // Borders first, so the regions sit on top of them.
        foreach (Region r in realm.Regions)
            foreach (string nb in r.NeighborIds)
                if (string.CompareOrdinal(r.Id, nb) < 0 && _layout.Centers.ContainsKey(nb))
                    DrawLine(ToScreen(_layout.Centers[r.Id]), ToScreen(_layout.Centers[nb]), new Color(Kit.PanelBorder, 1), 6, antialiased: true);

        foreach (Region r in realm.Regions)
            DrawRegion(r, font);

        foreach (Region r in realm.Regions)
        {
            List<Settlement> here = realm.Settlements.Where(s => s.RegionId == r.Id).ToList();
            for (int i = 0; i < here.Count; i++)
                DrawSettlement(here[i], SettlementPosition(r, i, here.Count), font);
        }

        if (Placement == PlacementTarget.None)
        {
            DrawString(font, new Vector2(12, Size.Y - 12), "Click a region or settlement for details.", HorizontalAlignment.Left, -1, 13, Kit.Dim);
        }
        else
        {
            var banner = new Rect2(0, 0, Size.X, 34);
            DrawRect(banner, new Color(Kit.Gold, 0.18f));
            DrawString(font, new Vector2(12, 23), _placementHint, HorizontalAlignment.Left, -1, 15, Kit.Gold);
        }
    }

    private void DrawRegion(Region r, Font font)
    {
        Vector2 center = ToScreen(_layout.Centers[r.Id]);
        float radius = _layout.Radii[r.Id] * _scale;
        Vector2[] outline = Blob(r.Id, center, radius);

        // Overgrazed land fades toward bare earth.
        double capacity = _session.Data.Biome(r.Biome).VegetationPerKm2 * r.AreaKm2;
        float green = capacity > 0 ? (float)Math.Clamp(r.Vegetation / capacity, 0, 1) : 1;
        Color fill = new Color("#6b5a45").Lerp(Kit.BiomeColor(r.Biome), 0.35f + 0.65f * green);

        DrawColoredPolygon(outline, fill);

        bool selected = SelectedId == r.Id && Placement == PlacementTarget.None;
        bool hovered = _hoverId == r.Id;
        bool target = Placement == PlacementTarget.Region;
        Color edge = hovered && target ? Kit.Gold
            : selected ? Kit.Gold
            : hovered ? Kit.Text
            : target ? new Color(Kit.Gold, 0.45f)
            : fill.Darkened(0.45f);
        DrawPolyline(Closed(outline), edge, selected || (hovered && target) ? 3 : 2, antialiased: true);

        // Name above the centre, with a soft shadow so it reads on any biome.
        const float labelWidth = 260;
        Vector2 labelPos = center + new Vector2(-labelWidth / 2, -radius * 0.5f);
        DrawString(font, labelPos + new Vector2(1, 1), r.Name, HorizontalAlignment.Center, labelWidth, 15, new Color(0, 0, 0, 0.6f));
        DrawString(font, labelPos, r.Name, HorizontalAlignment.Center, labelWidth, 15, Kit.Text);
        DrawString(font, labelPos + new Vector2(0, 16), r.Biome.ToString(), HorizontalAlignment.Center, labelWidth, 12, new Color(Kit.Text, 0.75f));
    }

    private void DrawSettlement(Settlement s, Vector2 pos, Font font)
    {
        Realm realm = _session.Realm;
        float size = 6 + 2.2f * (float)Math.Log10(Math.Max(10, s.Population));

        bool ready = ExpansionSystem.NextStage(realm, s) is not null
                     && ExpansionSystem.MissingRequirements(realm, _session.Data, s).Count == 0;
        if (ready) DrawCircle(pos, size + 7, new Color(Kit.Blessing, 0.35f)); // glow: awaiting a blessing
        if (Placement == PlacementTarget.Settlement)
            DrawArc(pos, size + 9, 0, Mathf.Tau, 32, _hoverId == s.Id ? Kit.Gold : new Color(Kit.Gold, 0.5f), 2, antialiased: true);

        bool selected = SelectedId == s.Id;
        DrawCircle(pos, size + 2, selected ? Kit.Gold : _hoverId == s.Id ? Kit.Text : new Color("#1a1a1a"));
        DrawCircle(pos, size, StageColor(s.Stage));

        string label = $"{s.Name}  {Fmt.Num(s.Population)}";
        Vector2 at = pos + new Vector2(-80, size + 16);
        DrawString(font, at + new Vector2(1, 1), label, HorizontalAlignment.Center, 160, 13, new Color(0, 0, 0, 0.7f));
        DrawString(font, at, label, HorizontalAlignment.Center, 160, 13, ready ? Kit.Blessing : Kit.Text);
    }

    /// <summary>Earthy brown for Barbarians, through silver, to gold at Tier 10 and beyond.</summary>
    private static Color StageColor(CivStage stage)
    {
        float t = Math.Clamp((float)stage / (float)CivStage.Tier10, 0, 1);
        return t < 0.5f
            ? new Color("#a0703c").Lerp(new Color("#c9ccd6"), t * 2)
            : new Color("#c9ccd6").Lerp(Kit.Gold, (t - 0.5f) * 2);
    }

    /// <summary>An irregular round outline, the same every time for the same region.</summary>
    private static Vector2[] Blob(string id, Vector2 center, float radius)
    {
        uint h = MapLayout.StableHash(id);
        float p1 = h % 628 / 100f, p2 = h / 628 % 628 / 100f, p3 = h / 394384 % 628 / 100f;
        const int points = 36;
        var outline = new Vector2[points];
        for (int i = 0; i < points; i++)
        {
            float a = Mathf.Tau * i / points;
            float wobble = 1 + 0.07f * Mathf.Sin(3 * a + p1) + 0.05f * Mathf.Sin(5 * a + p2) + 0.03f * Mathf.Sin(7 * a + p3);
            outline[i] = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius * wobble;
        }
        return outline;
    }

    private static Vector2[] Closed(Vector2[] points) => [.. points, points[0]]; // [.. x, y] = [*x, y] in Python

    // ================================================================ Geometry

    /// <summary>Tries the layout at 12 angles and keeps the one that can be drawn biggest.</summary>
    private void ChooseRotation()
    {
        _layoutForSize = Size;
        float bestScale = -1;
        for (int i = 0; i < 12; i++)
        {
            MapLayout turned = _baseLayout.Rotated(Mathf.Pi * i / 12);
            float scale = ScaleFor(turned.Bounds);
            if (scale > bestScale)
            {
                bestScale = scale;
                _layout = turned;
            }
        }
    }

    /// <summary>Scales and centres the layout to fill this control, with a margin.</summary>
    private void FitToView()
    {
        Rect2 b = _layout.Bounds;
        _scale = ScaleFor(b);
        _offset = Size / 2 - (b.Position + b.Size / 2) * _scale;
    }

    // Leave room around the edges for names and settlement labels.
    private float ScaleFor(Rect2 bounds)
    {
        Vector2 room = Size - new Vector2(60, 90);
        return Math.Min(room.X / bounds.Size.X, room.Y / bounds.Size.Y);
    }

    private Vector2 ToScreen(Vector2 layoutPoint) => layoutPoint * _scale + _offset;

    /// <summary>One settlement sits a little below the centre; several share a small ring.</summary>
    private Vector2 SettlementPosition(Region r, int i, int count)
    {
        Vector2 center = ToScreen(_layout.Centers[r.Id]);
        float radius = _layout.Radii[r.Id] * _scale;
        if (count == 1) return center + new Vector2(0, radius * 0.12f);
        float angle = Mathf.Tau * i / count + 0.6f;
        return center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.7f) * radius * 0.45f + new Vector2(0, radius * 0.1f);
    }

    /// <summary>What's under the mouse: a settlement first (they sit on top), then a region.</summary>
    private (string? SettlementId, string? RegionId) HitTest(Vector2 point)
    {
        Realm realm = _session.Realm;
        if (Placement != PlacementTarget.Region) // placing on a region: clicks on a town mean its region
            foreach (Region r in realm.Regions)
            {
                List<Settlement> here = realm.Settlements.Where(s => s.RegionId == r.Id).ToList();
                for (int i = 0; i < here.Count; i++)
                    if (point.DistanceTo(SettlementPosition(r, i, here.Count)) < 16) return (here[i].Id, null);
            }
        if (Placement == PlacementTarget.Settlement) return (null, null); // only towns count
        foreach (Region r in realm.Regions)
            if (point.DistanceTo(ToScreen(_layout.Centers[r.Id])) < _layout.Radii[r.Id] * _scale) return (null, r.Id);
        return (null, null);
    }

    // ================================================================ Input

    // C# vs Python: `@event` lets us use the keyword "event" as a parameter name.
    public override void _GuiInput(InputEvent @event)
    {
        // `is X name` checks the type and casts in one step, like isinstance() plus a variable.
        if (@event is InputEventMouseMotion motion)
        {
            (string? s, string? r) = HitTest(motion.Position);
            string? hover = s ?? r;
            if (hover != _hoverId)
            {
                _hoverId = hover;
                MouseDefaultCursorShape = hover is null ? CursorShape.Arrow : CursorShape.PointingHand;
                QueueRedraw();
            }
        }
        else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && Placement != PlacementTarget.None)
        {
            PlacementCancelled?.Invoke();
        }
        else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
        {
            (string? s, string? r) = HitTest(click.Position);
            if (s is not null) SettlementClicked?.Invoke(s);
            else if (r is not null) RegionClicked?.Invoke(r);
        }
    }
}
