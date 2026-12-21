using DivineRealm.Client.Backends;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// Details of the selected region or settlement (like the CLI's "region" and
/// "settlement" commands), plus the actions that apply to it.
/// </summary>
public partial class DetailPanel : PanelContainer
{
    private readonly GameSession _session;
    private readonly Label _title;
    private readonly RichTextLabel _body;
    private readonly Button _ascend;
    private string? _settlementId;
    private string? _regionId;

    public DetailPanel(GameSession session)
    {
        _session = session;

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 8);
        _title = Kit.Label("", Kit.Gold, 20);
        column.AddChild(_title);

        _body = new RichTextLabel { BbcodeEnabled = true, SizeFlagsVertical = SizeFlags.ExpandFill, SelectionEnabled = true };
        _body.AddThemeFontSizeOverride("normal_font_size", 14);
        _body.AddThemeFontSizeOverride("bold_font_size", 14);
        column.AddChild(_body);

        _ascend = new Button { Visible = false };
        _ascend.AddThemeFontSizeOverride("font_size", 16);
        _ascend.Pressed += () =>
        {
            if (_settlementId is { } id) // pattern: "if not None, call it id"
                _ = _session.Do(new GameAction.Ascend(id)); // the result shows up in the chronicle
        };
        column.AddChild(_ascend);

        AddChild(Kit.Card(column));
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        session.Changed += Refresh;
    }

    public void ShowSettlement(string id)
    {
        (_settlementId, _regionId) = (id, null);
        Refresh();
    }

    public void ShowRegion(string id)
    {
        (_settlementId, _regionId) = (null, id);
        Refresh();
    }

    public void Refresh()
    {
        Realm realm = _session.Realm;
        _ascend.Visible = false;

        if (_settlementId is not null && realm.FindSettlement(_settlementId) is { } s) ShowSettlementText(s);
        else if (_regionId is not null && realm.FindRegion(_regionId) is { } r) ShowRegionText(r);
        else
        {
            _title.Text = "Nothing selected";
            _body.Text = "Click a settlement or region on the map.";
        }
    }

    // ================================================================ Settlement

    private void ShowSettlementText(Settlement s)
    {
        Realm realm = _session.Realm;
        GameData data = _session.Data;
        var ctx = new TickContext(realm, data, new Pcg32(0)); // only used for housing numbers
        Region region = realm.FindRegion(s.RegionId)!;
        double faith = RealmStats.SettlementFaithPerDay(s, data, ModifierCalculator.Compute(realm, data)[s.RegionId]);

        _title.Text = $"{s.Name}  ·  {data.Stage(s.Stage).Name}";
        var t = new BbText();
        t.Field("Region", $"{region.Name} ({region.Biome})");
        t.Field("Population", $"{s.Population:N0}  ({ctx.Crowding(s):P0} of housing)");
        t.Field("Food stock", $"{s.FoodStock:N0}  (eats ~{s.Population * data.Balance.FoodPerPersonPerSeason:N0} a season)");
        t.Field("Stability", $"{Bar(s.Stability)} {s.Stability:P0}");
        t.Field("Knowledge", $"{s.Knowledge:N0}");
        t.Field("Faith", $"{faith:N1} coins/day");
        t.Field("Training", s.TrainingId is null ? "none" : data.TrainingsById[s.TrainingId].Name);

        var herds = realm.Herds.Where(h => h.SettlementId == s.Id && h.Count >= 1).ToList();
        t.Field("Livestock", herds.Count == 0 ? "none" : string.Join(", ", herds.Select(h => $"{h.Count:N0} {data.LivestockById[h.LivestockId].Name}")));

        CivStage? next = ExpansionSystem.NextStage(realm, s);
        List<string> missing = ExpansionSystem.MissingRequirements(realm, data, s);
        t.Line();
        if (next is null)
        {
            t.Line(missing.FirstOrDefault() ?? "", Kit.Dim);
        }
        else
        {
            StageDef stage = data.Stage(next.Value);
            // The price grows with the town's faith, so it is worked out for this town now.
            long cost = RealmStats.BlessingCost(realm, data, s, next.Value);
            string costText = cost == 0 ? "free" : $"{cost:N0} coins";
            if (missing.Count == 0)
            {
                t.Line($"Ready for the {stage.Name} age. It awaits your blessing.", Kit.Blessing);
            }
            else
            {
                t.Line($"To become {stage.Name}:", Kit.Text);
                foreach (string m in missing) t.Line($"  • {m}", Kit.Dim);
                t.Line($"  • then your blessing ({costText})", Kit.Dim);
            }

            _ascend.Visible = true;
            _ascend.Disabled = missing.Count > 0 || realm.Coins < cost;
            _ascend.Text = $"Bless into the {stage.Name} age ({costText})";
        }
        _body.Text = t.ToString();
    }

    // ================================================================ Region

    private void ShowRegionText(Region r)
    {
        Realm realm = _session.Realm;
        GameData data = _session.Data;
        BiomeDef biome = data.Biome(r.Biome);
        double capacity = biome.VegetationPerKm2 * r.AreaKm2;

        _title.Text = $"{r.Name}  ·  {r.Biome}";
        var t = new BbText();
        t.Field("Area", $"{r.AreaKm2:N0} km²");
        t.Field("Vegetation", $"{Bar(r.Vegetation / capacity)} {r.Vegetation / capacity:P0}");
        t.Field("Farm yield", $"×{biome.FarmYield}");
        t.Field("Borders", string.Join(", ", r.NeighborIds.Select(id => realm.FindRegion(id)?.Name ?? id)));        if (r.Features is { } land) // `is { } x`: not null, and call it x
        {
            // What the land is like, e.g. "41 hexes · river · coast · hills · peaks".
            var parts = new List<string> { $"{land.Hexes} hexes" };
            if (land.River > 0) parts.Add("river");
            if (land.Coast > 0) parts.Add("coast");
            if (land.Lake > 0) parts.Add("lake");
            if (land.Hills > 0) parts.Add("hills");
            if (land.Mountains > 0) parts.Add("peaks");
            t.Field("Land", string.Join("  ·  ", parts));

            // Terrain bonuses, added up per effect: "+21% food (river, coast)".
            foreach (var group in ModifierCalculator.TerrainBonuses(r, data.Balance).GroupBy(b => b.Effect.Effect))
            {
                string sources = string.Join(", ", group.Select(b => b.Effect.Feature.ToString().ToLowerInvariant()));
                t.Field("Terrain", $"+{group.Sum(b => b.Amount):0}% {EffectName(group.Key)} ({sources})", Kit.Good);
            }
        }

        var people = realm.Settlements.Where(s => s.RegionId == r.Id).ToList();
        t.Field("Settlements", people.Count == 0 ? "none" : string.Join(", ", people.Select(s => s.Name)));

        t.Line();
        t.Line("Wildlife", Kit.Gold);
        foreach (SpeciesPopulation p in realm.Species.Where(p => p.RegionId == r.Id).OrderByDescending(p => p.Count))
        {
            SpeciesDef def = data.SpeciesById[p.SpeciesId];
            string count = p.Count >= 1 ? Fmt.Num(p.Count) : "extinct";
            t.Field(def.Diet == Diet.Predator ? $"{def.Name} (predator)" : def.Name, count, def.Diet == Diet.Predator ? Kit.Bad : Kit.Text);
        }

        var buildings = realm.Buildings.Where(b => b.RegionId == r.Id).ToList();
        if (buildings.Count > 0)
        {
            t.Line();
            t.Line("Buildings", Kit.Gold);
            foreach (var group in buildings.GroupBy(b => b.BuildingId))
                t.Line($"  {data.BuildingsById[group.Key].Name}{(group.Count() > 1 ? $" ×{group.Count()}" : "")}", Kit.Text);
        }

        Modifiers mods = ModifierCalculator.Compute(realm, data)[r.Id];
        var active = Enum.GetValues<EffectType>().Where(e => mods[e] != 0).Select(e => $"{e} {mods[e]:+0.###;-0.###}").ToList();
        if (active.Count > 0)
        {
            t.Line();
            t.Line("Active effects", Kit.Gold);
            foreach (string a in active) t.Line($"  {a}", Kit.Dim);
        }
        _body.Text = t.ToString();
    }

    private static string Bar(double fraction)
    {
        int filled = (int)Math.Round(Math.Clamp(fraction, 0, 1) * 10);
        return new string('█', filled) + new string('░', 10 - filled);
    }

    /// <summary>Builds BBCode text line by line (like a tiny StringIO for coloured text).</summary>
    private sealed class BbText
    {
        private readonly System.Text.StringBuilder _sb = new();

        public void Field(string label, string value, Color? color = null) =>
            _sb.Append($"[color=#{Kit.Dim.ToHtml(false)}]{Esc(label)}:[/color]  [color=#{(color ?? Kit.Text).ToHtml(false)}]{Esc(value)}[/color]\n");

        public void Line(string text = "", Color? color = null) =>
            _sb.Append($"[color=#{(color ?? Kit.Text).ToHtml(false)}]{Esc(text)}[/color]\n");

        public override string ToString() => _sb.ToString();

        private static string Esc(string text) => text.Replace("[", "[lb]");
    }

    /// <summary>A short player-facing name for an effect.</summary>
    private static string EffectName(EffectType type) => type switch
    {
        EffectType.FoodProductionPct => "food",
        EffectType.DefensePct => "defence",
        EffectType.VegetationCapacityPct => "plant life",
        EffectType.VegetationRegrowthPct => "regrowth",
        EffectType.BirthRatePct => "births",
        EffectType.FaithPct => "faith",
        EffectType.KnowledgePct => "knowledge",
        _ => type.ToString(),
    };
}