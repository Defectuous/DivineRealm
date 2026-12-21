using DivineRealm.Client.Ui;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Map;

/// <summary>
/// Draws the realm's hex world: ocean, land coloured by biome, hills, peaks, rivers,
/// region borders and names, and settlements. Click a region or settlement to select it.
/// Mouse wheel zooms (toward the cursor), dragging pans, and the Fit button shows it all.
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

    // ---- Colours ----
    private static readonly Color DeepWater = new("#1b3a52");
    private static readonly Color ShallowWater = new("#2a5877");
    private static readonly Color LakeWater = new("#3a75a0");
    private static readonly Color RiverWater = new("#4f95c9");
    private static readonly Color BareEarth = new("#6b5a45");
    private static readonly Color BorderLine = new("#1d1a16");

    private readonly GameSession _session;
    private string? _hoverId;
    private Season _season; // the season being drawn

    // ---- View: layout units → pixels ----
    // The whole map fits the view at _zoom 1; _pan moves it (in pixels) from centred.
    private float _zoom = 1;
    private Vector2 _pan;
    private float _scale = 1;       // pixels per layout unit, worked out each draw
    private Vector2 _offset;        // pixel position of layout (0, 0)

    // ---- Mouse dragging ----
    private bool _pressed;          // left or middle button held
    private bool _dragging;         // moved far enough to count as a drag, not a click
    private Vector2 _pressAt;
    private const float DragThreshold = 5;

    public MapView(GameSession session)
    {
        _session = session;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        // A small "Fit" button in the top-right corner resets zoom and pan.
        var fit = new Button { Text = "Fit", TooltipText = "Show the whole realm (or press F)", FocusMode = FocusModeEnum.None };
        fit.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        fit.Position += new Vector2(-12, 42);
        fit.Pressed += FitAll;
        AddChild(fit);

        session.Changed += QueueRedraw;   // QueueRedraw asks Godot to call _Draw next frame
        Resized += QueueRedraw;
    }

    /// <summary>Zooms to <paramref name="zoom"/> (1 = whole realm) around the middle of the view.</summary>
    public void ZoomCenter(float zoom)
    {
        UpdateTransform(Map);
        ZoomAt(Size / 2, zoom / _zoom);
    }

    public void FitAll()
    {
        _zoom = 1;
        _pan = Vector2.Zero;
        QueueRedraw();
    }

    /// <summary>The realm's map. Realms from an older server may arrive without one: build it here for display.</summary>
    private WorldMap Map
    {
        get
        {
            Realm realm = _session.Realm;
            if (realm.Map is null) WorldGenerator.EnsureMap(realm, _session.Data);
            return realm.Map!;
        }
    }

    // ================================================================ Drawing

    public override void _Draw()
    {
        Realm realm = _session.Realm;
        WorldMap map = Map;
        UpdateTransform(map);
        Font font = GetThemeDefaultFont();

        DrawRect(new Rect2(Vector2.Zero, Size), DeepWater);

        // Which hexes are on screen (a hex reaches 1 layout unit from its centre).
        var view = new Rect2(Vector2.Zero, Size).Grow(_scale * 1.2f);
        var visible = new List<int>();
        for (int i = 0; i < map.Count; i++)
            if (view.HasPoint(ToScreen(HexGeometry.Center(map.Width, i)))) visible.Add(i);

        _season = realm.Season;
        int hoverRegion = HoverRegionIndex(realm);
        int selectedRegion = SelectedRegionIndex(realm);

        foreach (int i in visible) DrawHexFill(realm, map, i, hoverRegion);
        foreach (int i in visible) DrawHexDetail(map, i);
        foreach (int i in visible) DrawRiver(map, i);
        foreach (int i in visible) DrawEdges(map, i, selectedRegion);

        // Region names, then settlements on top.
        for (int r = 0; r < realm.Regions.Count; r++)
            DrawRegionLabel(realm, map, r, font);
        foreach ((Settlement s, int hex) in SettlementHexes(realm, map))
            DrawSettlement(s, ToScreen(HexGeometry.Center(map.Width, hex)), font);

        DrawSeasonBadge(font, Placement == PlacementTarget.None ? 12 : 44);
        DrawSeasonBanner(font);

        if (Placement == PlacementTarget.None)
        {
            DrawString(font, new Vector2(12, Size.Y - 12), "Click a region or settlement for details.  Scroll to zoom, drag to move.", HorizontalAlignment.Left, -1, 13, Kit.Dim);
        }
        else
        {
            var banner = new Rect2(0, 0, Size.X, 34);
            DrawRect(banner, new Color(Kit.Gold, 0.18f));
            DrawString(font, new Vector2(12, 23), _placementHint, HorizontalAlignment.Left, -1, 15, Kit.Gold);
        }
    }

    private void DrawHexFill(Realm realm, WorldMap map, int i, int hoverRegion)
    {
        Vector2 center = ToScreen(HexGeometry.Center(map.Width, i));
        Vector2[] outline = HexOutline(center, 1.01f); // a hair larger, so no gaps show between hexes
        HexTerrain terrain = map.TerrainAt(i);

        if (terrain == HexTerrain.Ocean)
        {
            // Water next to land is shallower, which outlines the coast.
            if (Enumerable.Range(0, 6).Any(d => map.Neighbor(i, d) is int n && n >= 0 && map.IsLand(n)))
                DrawColoredPolygon(outline, ShallowWater);
            return;
        }
        if (terrain == HexTerrain.Lake)
        {
            DrawColoredPolygon(outline, _season == Season.Winter ? new Color("#a9c9dc") : LakeWater); // ice in winter
            return;
        }

        int owner = map.OwnerAt(i);
        Region region = realm.Regions[owner];
        Biome biome = map.BiomeAt(i) ?? region.Biome;

        // Overgrazed land fades toward bare earth; higher ground is a little lighter;
        // each hex varies slightly so the land doesn't look flat-painted.
        double capacity = _session.Data.Biome(region.Biome).VegetationPerKm2 * region.AreaKm2;
        float green = capacity > 0 ? (float)Math.Clamp(region.Vegetation / capacity, 0, 1) : 1;
        Color fill = BareEarth.Lerp(Kit.BiomeColor(biome), 0.35f + 0.65f * green);
        fill = SeasonTint(fill, biome, map.HeightAt(i));
        fill = fill.Lightened(map.HeightAt(i) * 0.018f);
        float jitter = (HexGeometry.StableHash(i) % 100) / 100f - 0.5f;
        fill = jitter > 0 ? fill.Lightened(jitter * 0.07f) : fill.Darkened(-jitter * 0.07f);

        // Hovering highlights the whole region; while placing on a region, so does being a target.
        if (owner == hoverRegion) fill = fill.Lightened(Placement == PlacementTarget.Region ? 0.22f : 0.12f);

        DrawColoredPolygon(outline, fill);
    }

    /// <summary>Little drawings that say what a hex is: peaks, hills, trees, reeds, dunes, snow.</summary>
    private void DrawHexDetail(WorldMap map, int i)
    {
        if (!map.IsLand(i) || _scale < 7) return; // too small to see
        Vector2 c = ToScreen(HexGeometry.Center(map.Width, i));
        float s = _scale;
        uint h = HexGeometry.StableHash(i);
        // C# vs Python: h is a uint (unsigned), and unsigned maths can't go below zero: 2u - 3
        // wraps around to 4,294,967,295. So convert to int before subtracting.
        Vector2 nudge = new(((int)(h % 7) - 3) * 0.04f * s, ((int)(h / 7 % 5) - 2) * 0.04f * s);

        switch (map.TerrainAt(i))
        {
            case HexTerrain.Mountains:
            {
                Vector2 top = c + nudge + new Vector2(0, -0.55f * s);
                Vector2[] peak = [top, c + nudge + new Vector2(0.5f * s, 0.35f * s), c + nudge + new Vector2(-0.5f * s, 0.35f * s)];
                DrawColoredPolygon(peak, new Color("#6e6a66"));
                Vector2[] snow = [top, top + new Vector2(0.17f * s, 0.3f * s), top + new Vector2(-0.17f * s, 0.3f * s)];
                DrawColoredPolygon(snow, new Color("#eef2f5"));
                DrawPolyline([.. peak, peak[0]], new Color("#3d3a37"), Math.Max(1, s * 0.05f), antialiased: true);
                return;
            }
            case HexTerrain.Hills:
            {
                Color hill = new(0.15f, 0.12f, 0.08f, 0.45f);
                DrawArc(c + nudge + new Vector2(-0.22f * s, 0.12f * s), 0.24f * s, Mathf.Pi, Mathf.Tau, 8, hill, Math.Max(1, s * 0.07f), true);
                DrawArc(c + nudge + new Vector2(0.22f * s, 0.2f * s), 0.2f * s, Mathf.Pi, Mathf.Tau, 8, hill, Math.Max(1, s * 0.07f), true);
                return;
            }
        }

        switch (map.BiomeAt(i))
        {
            case Biome.Forest:
                foreach (Vector2 at in new[] { new Vector2(-0.3f, 0.1f), new Vector2(0.25f, -0.15f), new Vector2(0.15f, 0.35f) })
                {
                    Vector2 p = c + nudge + at * s;
                    (Color crown, Color light) = _season switch
                    {
                        Season.Autumn => (new Color("#8c4a1f"), new Color("#d88a35")),
                        Season.Winter => (new Color("#2c4636"), new Color("#eef3f6")), // evergreen, snow on top
                        Season.Spring => (new Color("#2f6a35"), new Color("#7cc46a")),
                        _ => (new Color("#244f2c"), new Color("#3c7444")),
                    };
                    DrawCircle(p, 0.17f * s, crown);
                    DrawCircle(p + new Vector2(-0.04f, -0.05f) * s, 0.08f * s, light);
                }
                break;
            case Biome.Wetland:
                for (int k = 0; k < 3; k++)
                {
                    Vector2 p = c + nudge + new Vector2(-0.3f + 0.3f * k, (k % 2) * 0.2f - 0.05f) * s;
                    DrawLine(p, p + new Vector2(0.18f * s, 0), new Color("#2d6a8a"), Math.Max(1, s * 0.06f), true);
                }
                break;
            case Biome.Desert:
                DrawArc(c + nudge + new Vector2(0, 0.25f * s), 0.35f * s, Mathf.Pi * 1.15f, Mathf.Pi * 1.85f, 8, new Color("#a9874a"), Math.Max(1, s * 0.05f), true);
                break;
            case Biome.Tundra:
                for (int k = 0; k < 3; k++)
                    DrawCircle(c + nudge + new Vector2(-0.25f + 0.25f * k, (k % 2) * 0.22f - 0.1f) * s, 0.06f * s, new Color("#f4f8fa"));
                break;
            case Biome.Grassland when h % 3 == 0 && _season != Season.Winter:
                DrawLine(c + nudge, c + nudge + new Vector2(0.06f, -0.18f) * s, new Color("#5d7f3e"), Math.Max(1, s * 0.05f), true);
                DrawLine(c + nudge + new Vector2(0.12f, 0) * s, c + nudge + new Vector2(0.15f, -0.15f) * s, new Color("#5d7f3e"), Math.Max(1, s * 0.05f), true);
                break;
        }
    }

    /// <summary>A river runs from the hex centre to the next hex downstream (or to the shore).</summary>
    private void DrawRiver(WorldMap map, int i)
    {
        int dir = map.FlowAt(i);
        if (dir < 0) return;
        Vector2 from = ToScreen(HexGeometry.Center(map.Width, i));
        int next = map.Neighbor(i, dir);
        Vector2 to;
        if (next >= 0 && map.IsLand(next))
        {
            to = ToScreen(HexGeometry.Center(map.Width, next));
        }
        else
        {
            (Vector2 a, Vector2 b) = HexGeometry.Edge(dir);
            to = from + (a + b) / 2 * _scale;
        }
        Color water = _season == Season.Winter ? new Color("#bcdcef") : RiverWater;
        DrawLine(from, to, water, Math.Max(1.5f, _scale * 0.2f), antialiased: true);
        DrawCircle(from, Math.Max(0.75f, _scale * 0.1f), water); // round joints at bends
    }

    /// <summary>Coastlines and region borders, drawn along hex edges. The selected region's border is gold.</summary>
    private void DrawEdges(WorldMap map, int i, int selectedRegion)
    {
        if (!map.IsLand(i)) return;
        Vector2 c = ToScreen(HexGeometry.Center(map.Width, i));
        int owner = map.OwnerAt(i);
        for (int d = 0; d < 6; d++)
        {
            int n = map.Neighbor(i, d);
            bool water = n < 0 || !map.IsLand(n);
            int other = water ? -1 : map.OwnerAt(n);
            if (!water && other == owner) continue;

            (Vector2 a, Vector2 b) = HexGeometry.Edge(d);
            Vector2 p = c + a * _scale, q = c + b * _scale;
            bool selected = owner == selectedRegion || (other >= 0 && other == selectedRegion);

            if (selected)
                DrawLine(p, q, Kit.Gold, Math.Max(2.5f, _scale * 0.16f), true);
            else if (water)
                DrawLine(p, q, new Color(BorderLine, 0.55f), Math.Max(1, _scale * 0.06f), true);
            else if (owner < other) // each border once
                DrawLine(p, q, new Color(BorderLine, 0.85f), Math.Max(1.5f, _scale * 0.11f), true);
        }
    }

    private void DrawRegionLabel(Realm realm, WorldMap map, int r, Font font)
    {
        int hex = RegionLabelHex(map, r);
        if (hex < 0) return;
        Region region = realm.Regions[r];
        Vector2 at = ToScreen(HexGeometry.Center(map.Width, hex)) + new Vector2(0, -_scale * 0.9f);

        int size = (int)Math.Clamp(9 + _scale * 0.35f, 11, 22);
        const float width = 300;
        Vector2 pos = at + new Vector2(-width / 2, 0);
        // A dark halo (the text drawn offset in four directions) keeps names readable on any colour.
        foreach (Vector2 o in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
            DrawString(font, pos + o, region.Name, HorizontalAlignment.Center, width, size, new Color(0, 0, 0, 0.75f));
        DrawString(font, pos, region.Name, HorizontalAlignment.Center, width, size, Kit.Text);
        if (_scale >= 12)
        {
            Vector2 under = pos + new Vector2(0, size * 0.95f);
            foreach (Vector2 o in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
                DrawString(font, under + o, region.Biome.ToString(), HorizontalAlignment.Center, width, size - 3, new Color(0, 0, 0, 0.6f));
            DrawString(font, under, region.Biome.ToString(), HorizontalAlignment.Center, width, size - 3, new Color(Kit.Text, 0.85f));
        }
    }

    private void DrawSettlement(Settlement s, Vector2 pos, Font font)
    {
        Realm realm = _session.Realm;
        float size = 5 + 2.2f * (float)Math.Log10(Math.Max(10, s.Population)) + Math.Min(4, _scale * 0.08f);

        bool ready = ExpansionSystem.NextStage(realm, s) is not null
                     && ExpansionSystem.MissingRequirements(realm, _session.Data, s).Count == 0;
        if (ready) DrawCircle(pos, size + 7, new Color(Kit.Blessing, 0.35f)); // glow: awaiting a blessing
        if (Placement == PlacementTarget.Settlement)
            DrawArc(pos, size + 9, 0, Mathf.Tau, 32, _hoverId == s.Id ? Kit.Gold : new Color(Kit.Gold, 0.5f), 2, antialiased: true);

        bool selected = SelectedId == s.Id;
        DrawCircle(pos, size + 2, selected ? Kit.Gold : _hoverId == s.Id ? Kit.Text : new Color("#1a1a1a"));
        DrawCircle(pos, size, StageColor(s.Stage));

        string label = $"{s.Name}  {Fmt.Num(s.Population)}";
        Vector2 at = pos + new Vector2(-90, size + 15);
        foreach (Vector2 o in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
            DrawString(font, at + o, label, HorizontalAlignment.Center, 180, 13, new Color(0, 0, 0, 0.8f));
        DrawString(font, at, label, HorizontalAlignment.Center, 180, 13, ready ? Kit.Blessing : Kit.Text);
    }

    /// <summary>Earthy brown for Barbarians, through silver, to gold at Tier 10 and beyond.</summary>
    private static Color StageColor(CivStage stage)
    {
        float t = Math.Clamp((float)stage / (float)CivStage.Tier10, 0, 1);
        return t < 0.5f
            ? new Color("#a0703c").Lerp(new Color("#c9ccd6"), t * 2)
            : new Color("#c9ccd6").Lerp(Kit.Gold, (t - 0.5f) * 2);
    }

    // ================================================================ Seasons

    /// <summary>
    /// The land's colour this season: fresh green in spring, as-is in summer, gold and rust
    /// in autumn, snow in winter (more on high ground; deserts barely change).
    /// </summary>
    private Color SeasonTint(Color fill, Biome biome, int height) => _season switch
    {
        Season.Spring when biome is not Biome.Desert and not Biome.Tundra and not Biome.Mountain =>
            fill.Lerp(new Color("#86c95a"), 0.18f).Lightened(0.03f),
        Season.Autumn => biome switch
        {
            Biome.Forest => fill.Lerp(new Color("#a5642c"), 0.38f),
            Biome.Grassland or Biome.Coast => fill.Lerp(new Color("#c7a24e"), 0.4f),
            Biome.Wetland => fill.Lerp(new Color("#8b8a52"), 0.3f),
            _ => fill,
        },
        Season.Winter => biome switch
        {
            Biome.Desert => fill.Lerp(new Color("#d9d2c0"), 0.15f),
            Biome.Wetland or Biome.Coast => fill.Lerp(new Color("#e6edf1"), 0.45f + height * 0.03f),
            _ => fill.Lerp(new Color("#e9eff3"), 0.55f + height * 0.04f),
        },
        _ => fill,
    };

    /// <summary>The season's name, and what it means for believers, in the map's top-left corner.</summary>
    private void DrawSeasonBadge(Font font, float top)
    {
        string name = _season.ToString().ToUpperInvariant();
        string hint = Kit.SeasonText(_season).Short;
        Color color = Kit.SeasonColor(_season);
        var box = new Rect2(12, top, 10 + font.GetStringSize(hint, HorizontalAlignment.Left, -1, 12).X + 14, 44);
        DrawRect(box, new Color(0.06f, 0.08f, 0.1f, 0.72f));
        DrawRect(new Rect2(box.Position, new Vector2(4, box.Size.Y)), color); // coloured edge
        DrawString(font, box.Position + new Vector2(14, 19), name, HorizontalAlignment.Left, -1, 15, color);
        DrawString(font, box.Position + new Vector2(14, 36), hint, HorizontalAlignment.Left, -1, 12, Kit.Dim);
    }

    // ---- The "Autumn has come" banner ----
    private Season _bannerSeason;
    private double _bannerAge = double.MaxValue; // seconds since it appeared; MaxValue = hidden
    private const double BannerSeconds = 4.5;

    /// <summary>Shows a big banner announcing <paramref name="season"/> for a few seconds.</summary>
    public void AnnounceSeason(Season season)
    {
        _bannerSeason = season;
        _bannerAge = 0;
        QueueRedraw();
    }

    // _Process runs every frame; only while the banner shows does the map need redrawing.
    public override void _Process(double delta)
    {
        if (_bannerAge > BannerSeconds) return;
        _bannerAge += delta;
        QueueRedraw();
    }

    private void DrawSeasonBanner(Font font)
    {
        if (_bannerAge > BannerSeconds) return;
        // Fade in for 0.4 s, hold, fade out over the last second.
        float alpha = (float)Math.Min(Math.Min(_bannerAge / 0.4, 1), Math.Max(0, (BannerSeconds - _bannerAge) / 1.0));
        Color color = Kit.SeasonColor(_bannerSeason);
        string title = $"{_bannerSeason} has come";
        string hint = Kit.SeasonText(_bannerSeason).Short;

        var box = new Rect2(Size.X / 2 - 260, Size.Y * 0.2f, 520, 92);
        DrawRect(box, new Color(0.05f, 0.07f, 0.09f, 0.8f * alpha));
        DrawRect(new Rect2(box.Position, new Vector2(box.Size.X, 3)), new Color(color, alpha));
        DrawRect(new Rect2(box.Position + new Vector2(0, box.Size.Y - 3), new Vector2(box.Size.X, 3)), new Color(color, alpha));
        DrawString(font, box.Position + new Vector2(0, 46), title, HorizontalAlignment.Center, box.Size.X, 32, new Color(color, alpha));
        DrawString(font, box.Position + new Vector2(0, 74), hint, HorizontalAlignment.Center, box.Size.X, 15, new Color(Kit.Text, alpha));
    }

    private Vector2[] HexOutline(Vector2 center, float size) =>
        HexGeometry.Corners.Select(c => center + c * (_scale * size)).ToArray();

    // ================================================================ Where things go

    /// <summary>The hex nearest the middle of a region (it may curve, so the true middle can be outside it).</summary>
    private static int RegionLabelHex(WorldMap map, int region)
    {
        var hexes = new List<int>();
        Vector2 sum = Vector2.Zero;
        for (int i = 0; i < map.Count; i++)
            if (map.OwnerAt(i) == region) { hexes.Add(i); sum += HexGeometry.Center(map.Width, i); }
        if (hexes.Count == 0) return -1;
        Vector2 middle = sum / hexes.Count;
        return hexes.OrderBy(i => HexGeometry.Center(map.Width, i).DistanceSquaredTo(middle)).ThenBy(i => i).First();
    }

    /// <summary>
    /// Picks a hex for each settlement: the first in a region near its middle, preferring
    /// rivers, coast and lakes (where real towns grow); later ones spread out from the others.
    /// Worked out from the map each time, so it never needs saving.
    /// </summary>
    private static List<(Settlement Settlement, int Hex)> SettlementHexes(Realm realm, WorldMap map)
    {
        var result = new List<(Settlement, int)>();
        for (int r = 0; r < realm.Regions.Count; r++)
        {
            string regionId = realm.Regions[r].Id;
            List<Settlement> here = realm.Settlements.Where(s => s.RegionId == regionId).ToList();
            if (here.Count == 0) continue;

            int labelHex = RegionLabelHex(map, r);
            List<int> hexes = Enumerable.Range(0, map.Count)
                .Where(i => map.OwnerAt(i) == r && map.TerrainAt(i) != HexTerrain.Mountains).ToList();
            if (hexes.Count == 0) hexes = Enumerable.Range(0, map.Count).Where(i => map.OwnerAt(i) == r).ToList();

            var taken = new List<int>();
            foreach (Settlement s in here)
            {
                int best = -1;
                double bestScore = double.MinValue;
                foreach (int i in hexes)
                {
                    if (taken.Contains(i) && taken.Count < hexes.Count) continue;
                    // Near the middle, but not on or right next to the region's name, so both stay readable.
                    int fromName = WorldMap.Distance(map.Width, i, labelHex);
                    double score = (map.FlowAt(i) >= 0 ? 2 : 0)
                                   + (Touches(map, i, HexTerrain.Ocean) ? 1 : 0)
                                   + (Touches(map, i, HexTerrain.Lake) ? 1 : 0)
                                   - 0.25 * fromName
                                   - (fromName == 0 ? 4 : fromName == 1 ? 2.5 : 0);
                    if (taken.Count > 0)
                        score += 1.2 * Math.Min(3, taken.Min(t => WorldMap.Distance(map.Width, i, t)));
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                taken.Add(best);
                result.Add((s, best));
            }
        }
        return result;
    }

    private static bool Touches(WorldMap map, int i, HexTerrain terrain) =>
        Enumerable.Range(0, 6).Any(d => map.Neighbor(i, d) is int n && n >= 0 && map.TerrainAt(n) == terrain);

    private int HoverRegionIndex(Realm realm)
    {
        if (_hoverId is null || Placement == PlacementTarget.Settlement) return -1;
        return realm.Regions.FindIndex(r => r.Id == _hoverId);
    }

    private int SelectedRegionIndex(Realm realm)
    {
        if (SelectedId is null || Placement != PlacementTarget.None) return -1;
        return realm.Regions.FindIndex(r => r.Id == SelectedId);
    }

    // ================================================================ View transform

    private void UpdateTransform(WorldMap map)
    {
        // Show only the part of the grid that has land, plus a margin of sea.
        Rect2 bounds = LandBounds(map);
        Vector2 room = Size - new Vector2(40, 70);
        float fitScale = Math.Max(0.1f, Math.Min(room.X / bounds.Size.X, room.Y / bounds.Size.Y));
        _scale = fitScale * _zoom;
        _offset = Size / 2 - (bounds.Position + bounds.Size / 2) * _scale + _pan;
    }

    private static Rect2 LandBounds(WorldMap map)
    {
        Rect2? box = null;
        for (int i = 0; i < map.Count; i++)
        {
            if (!map.IsLand(i)) continue;
            var hex = new Rect2(HexGeometry.Center(map.Width, i) - Vector2.One, Vector2.One * 2);
            box = box?.Merge(hex) ?? hex; // `?.` calls only if not null; `??` then falls back
        }
        return (box ?? HexGeometry.Bounds(map.Width, map.Height)).Grow(1.5f);
    }

    private Vector2 ToScreen(Vector2 layoutPoint) => layoutPoint * _scale + _offset;
    private Vector2 ToLayout(Vector2 screenPoint) => (screenPoint - _offset) / _scale;

    /// <summary>Zooms by <paramref name="factor"/>, keeping the point under <paramref name="anchor"/> still.</summary>
    private void ZoomAt(Vector2 anchor, float factor)
    {
        float newZoom = Math.Clamp(_zoom * factor, 1, 8);
        if (Mathf.IsEqualApprox(newZoom, _zoom)) return;
        Vector2 layoutPoint = ToLayout(anchor);
        _zoom = newZoom;
        UpdateTransform(Map); // new scale, old pan
        // Shift the pan so layoutPoint lands back under the cursor.
        _pan += anchor - ToScreen(layoutPoint);
        if (_zoom <= 1.001f) _pan = Vector2.Zero; // fully zoomed out: recentre
        ClampPan();
        QueueRedraw();
    }

    /// <summary>Keeps at least part of the map on screen.</summary>
    private void ClampPan()
    {
        Vector2 limit = Size * 0.5f * _zoom;
        _pan = new Vector2(Math.Clamp(_pan.X, -limit.X, limit.X), Math.Clamp(_pan.Y, -limit.Y, limit.Y));
    }

    // ================================================================ Hit testing

    /// <summary>What's under the mouse: a settlement first (they sit on top), then a region.</summary>
    private (string? SettlementId, string? RegionId) HitTest(Vector2 point)
    {
        Realm realm = _session.Realm;
        WorldMap map = Map;
        if (Placement != PlacementTarget.Region) // placing on a region: clicks on a town mean its region
            foreach ((Settlement s, int hex) in SettlementHexes(realm, map))
                if (point.DistanceTo(ToScreen(HexGeometry.Center(map.Width, hex))) < Math.Max(12, _scale * 0.6f))
                    return (s.Id, null);
        if (Placement == PlacementTarget.Settlement) return (null, null); // only towns count

        int i = HexGeometry.HexAt(map.Width, map.Height, ToLayout(point));
        if (i < 0 || !map.IsLand(i)) return (null, null);
        return (null, realm.Regions[map.OwnerAt(i)].Id);
    }

    // ================================================================ Input

    // C# vs Python: `@event` lets us use the keyword "event" as a parameter name.
    public override void _GuiInput(InputEvent @event)
    {
        // `is X name` checks the type and casts in one step, like isinstance() plus a variable.
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true } wheel:
                ZoomAt(wheel.Position, 1.15f);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true } wheel:
                ZoomAt(wheel.Position, 1 / 1.15f);
                AcceptEvent();
                break;
            case InputEventMagnifyGesture pinch: // trackpad pinch
                ZoomAt(pinch.Position, pinch.Factor);
                break;
            case InputEventPanGesture pan: // trackpad two-finger scroll
                _pan -= pan.Delta * 8;
                ClampPan();
                QueueRedraw();
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } when Placement != PlacementTarget.None:
                PlacementCancelled?.Invoke();
                break;

            case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Middle } button:
                if (button.Pressed)
                {
                    _pressed = true;
                    _dragging = false;
                    _pressAt = button.Position;
                }
                else if (_pressed)
                {
                    _pressed = false;
                    // A press and release without moving is a click (left button only).
                    if (!_dragging && button.ButtonIndex == MouseButton.Left) Click(button.Position);
                    _dragging = false;
                    MouseDefaultCursorShape = _hoverId is null ? CursorShape.Arrow : CursorShape.PointingHand;
                }
                break;

            case InputEventMouseMotion motion:
                if (_pressed && (_dragging || motion.Position.DistanceTo(_pressAt) > DragThreshold))
                {
                    // The first drag step also catches up the few pixels moved before it counted as a drag.
                    _pan += _dragging ? motion.Relative : motion.Position - _pressAt;
                    _dragging = true;
                    ClampPan();
                    MouseDefaultCursorShape = CursorShape.Drag;
                    QueueRedraw();
                    break;
                }
                (string? s, string? r) = HitTest(motion.Position);
                string? hover = s ?? r;
                if (hover != _hoverId)
                {
                    _hoverId = hover;
                    MouseDefaultCursorShape = hover is null ? CursorShape.Arrow : CursorShape.PointingHand;
                    QueueRedraw();
                }
                break;
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F }) FitAll();
    }

    private void Click(Vector2 position)
    {
        (string? s, string? r) = HitTest(position);
        if (s is not null) SettlementClicked?.Invoke(s);
        else if (r is not null) RegionClicked?.Invoke(r);
    }
}
