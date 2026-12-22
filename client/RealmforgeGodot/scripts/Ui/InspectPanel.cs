using Godot;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Ui;

/// <summary>
/// The box in the bottom-left corner describing what is selected: a believer (what they're
/// doing, health and needs, skills) or a tile (ground, plant, building, items). Hidden when
/// nothing is selected.
/// </summary>
public partial class InspectPanel : PanelContainer
{
    private readonly Label _title = Kit.Label("", 18, Kit.Gold);
    private readonly Label _subtitle = Kit.Label("", 14, Kit.Text);
    private readonly GridContainer _needs = new() { Columns = 2 };
    private readonly ProgressBar _health = Kit.Bar(Kit.Good), _food = Kit.Bar(new Color("e3b65b")),
        _rest = Kit.Bar(Kit.Boost), _worship = Kit.Bar(new Color("c9a0ff"));
    private readonly Label _details = Kit.Label("", 13, Kit.Dim);

    public InspectPanel()
    {
        AddThemeStyleboxOverride("panel", Kit.Glass(14, 10));
        CustomMinimumSize = new Vector2(360, 0);
        VBoxContainer column = Kit.Column(5);
        AddChild(column);
        column.AddChild(_title);
        column.AddChild(_subtitle);

        _needs.AddThemeConstantOverride("h_separation", 10);
        foreach ((string name, ProgressBar bar) in new[] { ("Health", _health), ("Food", _food), ("Rest", _rest), ("Worship", _worship) })
        {
            _needs.AddChild(Kit.Label(name, 13, Kit.Dim));
            bar.CustomMinimumSize = new Vector2(250, 9);
            bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            _needs.AddChild(bar);
        }
        column.AddChild(_needs);
        _details.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _details.CustomMinimumSize = new Vector2(330, 0);
        column.AddChild(_details);
        Visible = false;
    }

    public void ShowNothing() => Visible = false;

    public void ShowPawn(PawnView p)
    {
        Visible = true;
        _needs.Visible = true;
        _title.Text = $"{p.Name}, {p.Age}";
        _subtitle.Text = p.Activity + (p.CarryCount is { } n ? $"  ·  carrying {n} {p.CarryKind?.ToLower()}" : "");
        _health.Value = p.Health;
        _food.Value = p.Food;
        _rest.Value = p.Rest;
        _worship.Value = p.Worship;
        _details.Text = "Skills:  " + string.Join("   ", Enum.GetValues<Skill>().Select(s => $"{s} {p.Skills[(int)s]}"));
    }

    public void ShowTile(ZoneView z, int x, int y)
    {
        Visible = true;
        _needs.Visible = false;
        int i = y * z.Width + x;
        var plant = (Plant)z.Plants[i];
        var structure = (Structure)z.Structures[i];

        _title.Text = structure switch
        {
            Structure.Shrine => "Shrine",
            Structure.Wall => "Wooden wall",
            Structure.Bed => "Bed",
            _ => plant switch
            {
                Plant.Tree => "Tree",
                Plant.BerryBush => "Berry bush",
                Plant.Crop => "Crop",
                _ => ((Terrain)z.Terrain[i]).ToString(),
            },
        };

        var lines = new List<string>();
        if (plant == Plant.Crop) lines.Add(z.Growth[i] == 255 ? "Ripe, ready to harvest" : $"Growing: {z.Growth[i] * 100 / 255}%");
        if (plant == Plant.BerryBush) lines.Add(z.Growth[i] == 255 ? "Berries ripe" : $"Berries growing: {z.Growth[i] * 100 / 255}%");
        if (plant == Plant.Tree) lines.Add("Can be chopped for wood");
        if (structure == Structure.Shrine) lines.Add("Believers pray here");
        if (z.Blueprints.FirstOrDefault(b => b.X == x && b.Y == y) is { } bp)
            lines.Add($"Planned {bp.Kind.ToString().ToLower()}: {bp.WoodDelivered}/{ZoneRules.WoodFor(bp.Kind)} wood, built {bp.Progress * 100:0}%");
        if (z.Items.FirstOrDefault(it => it.X == x && it.Y == y) is { } stack) lines.Add($"{stack.Count} {stack.Kind.ToString().ToLower()} stored here");
        _subtitle.Text = lines.Count > 0 ? lines[0] : "";

        var tags = new List<string> { $"Ground: {(Terrain)z.Terrain[i]}" };
        if (z.Farm[i] != 0) tags.Add("growing zone");
        if (z.Stockpile[i] != 0) tags.Add("stockpile");
        tags.Add($"({x}, {y})");
        _details.Text = string.Join("\n", lines.Skip(1).Append(string.Join("  ·  ", tags)));
    }
}
