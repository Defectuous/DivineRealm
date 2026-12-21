using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// Divine commands: orders the believers follow for a while (focus on farming, don't
/// hunt here, found a city, choose a Growth Road...), plus the ones currently in force.
/// </summary>
public partial class CommandsPanel : VBoxContainer
{
    /// <summary>Raised with a command id when the player presses Issue. Main asks for a target if needed.</summary>
    public event Action<string>? CommandRequested;

    private readonly GameSession _session;
    private readonly List<(CommandDef Command, Label Name, Label Cost, Label Note, Button Issue)> _rows = [];
    private readonly VBoxContainer _active;

    public CommandsPanel(GameSession session)
    {
        _session = session;
        AddThemeConstantOverride("separation", 8);

        Label intro = Kit.Label("Believers follow your commands for a time, then return to their own priorities.", Kit.Dim, 13);
        intro.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(intro);

        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);

        // Commands in force come first, so they're seen without scrolling.
        _active = new VBoxContainer();
        list.AddChild(_active);

        foreach (CommandDef c in session.Data.Commands)
            list.AddChild(BuildRow(c));

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(list);
        AddChild(scroll);

        session.Changed += Refresh;
        Refresh();
    }

    private Control BuildRow(CommandDef c)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);

        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        Label name = Kit.Label(c.Name, Kit.Text, 15);
        Label description = Kit.Label(c.Description, Kit.Dim, 12);
        description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Label note = Kit.Label("", Kit.Dim, 11);
        text.AddChild(name);
        text.AddChild(description);
        text.AddChild(note);
        row.AddChild(text);

        Label cost = Kit.Label($"{c.Cost:N0}", Kit.Gold, 15);
        cost.CustomMinimumSize = new Vector2(70, 0);
        cost.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(cost);

        var issue = new Button { Text = "Issue", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        issue.Pressed += () => CommandRequested?.Invoke(c.Id);
        row.AddChild(issue);

        _rows.Add((c, name, cost, note, issue));
        return row;
    }

    public void Refresh()
    {
        Realm realm = _session.Realm;
        foreach ((CommandDef c, Label name, Label cost, Label note, Button issue) in _rows)
        {
            bool locked = realm.HighestStage < c.MinStage;
            bool affordable = realm.Coins >= c.Cost;
            string target = c.Target switch
            {
                CommandTarget.Region => "aimed at a region",
                CommandTarget.Settlement => "aimed at a settlement",
                _ => "for the whole realm",
            };
            note.Text = locked ? $"Needs a {_session.Data.Stage(c.MinStage).Name} settlement" : target;
            name.AddThemeColorOverride("font_color", locked ? Kit.Dim : Kit.Text);
            cost.AddThemeColorOverride("font_color", locked ? Kit.Dim : affordable ? Kit.Gold : Kit.Bad);
            issue.Disabled = locked || !affordable;
        }

        // Commands in force: rebuilt each time (there are only a few).
        foreach (Node child in _active.GetChildren()) child.QueueFree();
        if (realm.ActiveCommands.Count > 0 || realm.ChosenRoad is not null)
        {
            _active.AddChild(Kit.Label("In force", Kit.Gold, 16));
            foreach (ActiveCommand a in realm.ActiveCommands)
            {
                string commandName = _session.Data.CommandsById[a.CommandId].Name;
                string targetName = a.TargetId is null ? "the realm"
                    : realm.FindSettlement(a.TargetId)?.Name ?? realm.FindRegion(a.TargetId)?.Name ?? a.TargetId;
                _active.AddChild(Kit.Label($"{commandName}  ·  {targetName}  ·  until {Realm.FormatTick(a.ExpiresAtTick)}", Kit.Text, 13));
            }
            if (realm.ChosenRoad is { } road)
                _active.AddChild(Kit.Label($"Growth Road chosen: {_session.Data.Stage(road).Name}", Kit.Blessing, 13));
            _active.AddChild(new HSeparator());
        }
    }
}
