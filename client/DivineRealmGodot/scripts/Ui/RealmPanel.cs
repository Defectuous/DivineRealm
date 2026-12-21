using DivineRealm.Client.Backends;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Time;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// The realm as a whole: its talents, time speeds, the army (with formations), and the
/// sandbox "skip years" button for testing.
/// </summary>
public partial class RealmPanel : ScrollContainer
{
    private readonly GameSession _session;
    private readonly Label _talents;
    private readonly Label _speeds;
    private readonly VBoxContainer _army;

    public RealmPanel(GameSession session)
    {
        _session = session;
        HorizontalScrollMode = ScrollMode.Disabled;

        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        column.AddChild(Kit.Label("Talents", Kit.Gold, 16));
        _talents = Wrapped(Kit.Label("", Kit.Text, 13));
        column.AddChild(_talents);

        column.AddChild(new HSeparator());
        column.AddChild(Kit.Label("Time speed", Kit.Gold, 16));
        _speeds = Wrapped(Kit.Label("", Kit.Text, 13));
        column.AddChild(_speeds);

        column.AddChild(new HSeparator());
        column.AddChild(Kit.Label("Army", Kit.Gold, 16));
        _army = new VBoxContainer();
        _army.AddThemeConstantOverride("separation", 6);
        column.AddChild(_army);

        // The sandbox only exists offline: online, the server owns time.
        var sandboxBox = new VBoxContainer { Visible = session.CanUseSandbox };
        sandboxBox.AddThemeConstantOverride("separation", 8);
        column.AddChild(sandboxBox);
        sandboxBox.AddChild(new HSeparator());
        sandboxBox.AddChild(Kit.Label("Sandbox (testing, offline only)", Kit.Gold, 16));
        sandboxBox.AddChild(Wrapped(Kit.Label("Runs years instantly, like the CLI's advance command. Handy for testing balance; it skips the real-time wait.", Kit.Dim, 12)));
        var sandbox = new HBoxContainer();
        sandbox.AddThemeConstantOverride("separation", 8);
        var years = new SpinBox { MinValue = 1, MaxValue = 1000, Value = 10 };
        var skip = new Button { Text = "Skip ahead" };
        skip.Pressed += () => _session.AdvanceYears((int)years.Value);
        sandbox.AddChild(years);
        sandbox.AddChild(Kit.Label("years", Kit.Text, 14));
        sandbox.AddChild(skip);
        sandboxBox.AddChild(sandbox);

        session.Changed += Refresh;
        Refresh();
    }

    private static Label Wrapped(Label label)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    public void Refresh()
    {
        Realm realm = _session.Realm;
        GameData data = _session.Data;

        string talents = TalentText(realm.Talent);
        if (realm.HiddenTalent is not null)
            talents += "\n" + (realm.DemigodSinceTick is not null
                ? "Hidden: " + TalentText(realm.HiddenTalent)
                : $"Hidden: ??? (something stirs in your realm; it reveals itself at Demigod, {data.Balance.DemigodFaithPerDay:N0} faith/day)");
        _talents.Text = talents;

        _speeds.Text = string.Join("\n", data.Balance.SpeedOptions.Select(o =>
            $"x{o.Multiplier}: {TimeController.YearsPerRealDay(data, o.Multiplier):N0} realm years per real day, " +
            TimeController.SpeedCostText(realm, data, o) +
            (o.Multiplier == realm.SpeedMultiplier ? "   (current)" : "")))
            + "\nChange speed with the picker in the top bar. Faster time is paid with a share of each season's faith, so it never runs you out of coins.";

        RebuildArmy();
    }

    private void RebuildArmy()
    {
        foreach (Node child in _army.GetChildren()) child.QueueFree();
        Realm realm = _session.Realm;
        GameData data = _session.Data;

        if (realm.Army.Count == 0)
        {
            _army.AddChild(Wrapped(Kit.Label("No soldiers. Place a training card (e.g. Hunting Drills) on a settlement and it will train them over time.", Kit.Dim, 13)));
            return;
        }

        foreach (ArmyUnit u in realm.Army)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            string gear = u.GearId is null ? "no gear" : data.GearById[u.GearId].Name;
            Label info = Kit.Label($"{u.Name}: {u.Count:N0} tier-{u.Tier} soldiers, {gear}, power {RealmStats.UnitPower(u, data):N0}", Kit.Text, 13);
            info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddChild(info);

            // Formation picker: only the formations this realm has unlocked.
            var formations = new OptionButton { SizeFlagsVertical = SizeFlags.ShrinkCenter };
            var unlocked = data.Formations.Where(f => realm.HighestStage >= f.MinStage).ToList();
            for (int i = 0; i < unlocked.Count; i++)
            {
                formations.AddItem($"{unlocked[i].Name} ×{unlocked[i].PowerMultiplier}");
                if (unlocked[i].Id == u.FormationId) formations.Selected = i;
            }
            string unitId = u.Id;
            formations.ItemSelected += index =>
                _ = _session.Do(new GameAction.Formation(unitId, unlocked[(int)index].Id));
            row.AddChild(formations);
            _army.AddChild(row);
        }
        _army.AddChild(Kit.Label($"Total power {RealmStats.ArmyPower(realm, data):N0}. Raids and defense arrive in a later phase.", Kit.Dim, 12));
    }

    private string TalentText(RealmTalent talent) =>
        _session.Data.TalentsById.TryGetValue(talent.TalentId, out TalentDef? def)
            ? $"{def.Name} ({talent.Grade}, +{_session.Data.Balance.TalentGradeBonusPct[(int)talent.Grade]}%): {def.Description}"
            : $"{talent.TalentId} ({talent.Grade})";
}
