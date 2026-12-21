using DivineRealm.Client.Backends;
using DivineRealm.Sim.Combat;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// Rival gods: the NPC worlds in the server's public pool, your defence, which units to
/// send, a Raid button per rival, and your battle reports (raids you made and suffered).
/// </summary>
public partial class RivalsPanel : ScrollContainer
{
    private readonly GameSession _session;
    private readonly Label _status;
    private readonly VBoxContainer _units;
    private readonly VBoxContainer _rivals;
    private readonly VBoxContainer _reports;
    private readonly HashSet<string> _unchecked = []; // units the player chose NOT to send
    private List<RivalView> _rivalList = [];

    public RivalsPanel(GameSession session)
    {
        _session = session;
        HorizontalScrollMode = ScrollMode.Disabled;

        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 8);
        AddChild(column);

        var header = new HBoxContainer();
        header.AddChild(Kit.Label("Rival gods", Kit.Gold, 16));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var refresh = new Button { Text = "Scout again", Visible = session.IsOnline };
        refresh.Pressed += () => _ = LoadRivals();
        header.AddChild(refresh);
        column.AddChild(header);

        _status = Wrapped(Kit.Label("", Kit.Dim, 12));
        column.AddChild(_status);

        column.AddChild(Kit.Label("Send into battle", Kit.Gold, 14));
        _units = new VBoxContainer();
        column.AddChild(_units);

        column.AddChild(new HSeparator());
        _rivals = new VBoxContainer();
        _rivals.AddThemeConstantOverride("separation", 4);
        column.AddChild(_rivals);

        column.AddChild(new HSeparator());
        column.AddChild(Kit.Label("Battle reports", Kit.Gold, 16));
        _reports = new VBoxContainer();
        _reports.AddThemeConstantOverride("separation", 6);
        column.AddChild(_reports);

        session.Changed += Refresh;
        // Scout when the tab is first shown, not at start-up.
        VisibilityChanged += () => { if (IsVisibleInTree() && _rivalList.Count == 0) _ = LoadRivals(); };
        Refresh();
    }

    private static Label Wrapped(Label label)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    private async Task LoadRivals()
    {
        if (!_session.IsOnline)
        {
            Refresh();
            return;
        }
        _status.Text = "Your scouts ride out...";
        _rivalList = await _session.RivalsAsync() ?? [];
        Refresh();
    }

    public void Refresh()
    {
        Realm realm = _session.Realm;
        GameData data = _session.Data;
        CivStage raidable = data.Balance.Combat.RaidableFromStage;

        string? main = BattleSystem.MainRegion(realm);
        double defence = main is null ? 0 : BattleSystem.DefencePower(realm, data, main);
        string where = main is null ? "" : $" at {realm.FindRegion(main)!.Name}";
        _status.Text = !_session.IsOnline
            ? "Rival gods live on the server: play online to meet them. (Offline realms are never raided.)"
            : !BattleSystem.CanFight(realm, data)
                ? $"Your realm is protected until your believers reach the {data.Stage(raidable).Name} age. Rivals can't raid you, and you can't raid them yet."
                : $"Your defence{where}: about {Fmt.Num(defence)} (soldiers there, half of those elsewhere, armed believers, walls and terrain). " +
                  "Rivals raid with forces sized to it. Win to carry off coins and resources; break a world to take everything it stored.";

        RebuildUnits(realm, data);
        RebuildRivals(realm, data);
        RebuildReports(realm);
    }

    private List<string> ChosenUnits() =>
        _session.Realm.Army.Where(u => u.Count > 0 && !_unchecked.Contains(u.Id)).Select(u => u.Id).ToList();

    private void RebuildUnits(Realm realm, GameData data)
    {
        foreach (Node child in _units.GetChildren()) child.QueueFree();
        List<ArmyUnit> ready = realm.Army.Where(u => u.Count > 0).ToList();
        if (ready.Count == 0)
        {
            _units.AddChild(Wrapped(Kit.Label("No soldiers. Place a training card on a settlement to raise an army.", Kit.Dim, 12)));
            return;
        }
        foreach (ArmyUnit u in ready)
        {
            string id = u.Id;
            var box = new CheckBox
            {
                Text = $"{u.Name}: {u.Count:N0} soldiers, power {Fmt.Num(RealmStats.UnitPower(u, data))}",
                ButtonPressed = !_unchecked.Contains(id),
            };
            box.Toggled += on =>
            {
                if (on) _unchecked.Remove(id); else _unchecked.Add(id);
                RebuildRivals(_session.Realm, _session.Data); // the odds change with the force
            };
            _units.AddChild(box);
        }
    }

    private void RebuildRivals(Realm realm, GameData data)
    {
        foreach (Node child in _rivals.GetChildren()) child.QueueFree();
        if (!_session.IsOnline) return;
        if (_rivalList.Count == 0)
        {
            _rivals.AddChild(Kit.Label("No rivals scouted yet.", Kit.Dim, 12));
            return;
        }

        double attack = ChosenUnits().Sum(id => RealmStats.UnitPower(realm.FindUnit(id)!, data));
        bool canFight = BattleSystem.CanFight(realm, data);
        foreach (RivalView rival in _rivalList)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            double odds = rival.DefencePower <= 0 ? 99 : attack / rival.DefencePower;
            (string verdict, Color color) = odds >= 1.5 ? ("favourable", Kit.Good) : odds >= 1 ? ("even", Kit.Gold) : ("risky", Kit.Bad);
            Label info = Wrapped(Kit.Label(
                $"{rival.Name}  ·  {rival.Age}  ·  ~{rival.Soldiers:N0} soldiers, defence ~{Fmt.Num(rival.DefencePower)}" +
                (canFight && rival.CanBeRaided && attack > 0 ? $"  ·  your odds: {verdict}" : ""),
                rival.CanBeRaided ? (canFight && attack > 0 ? color : Kit.Text) : Kit.Dim, 13));
            info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(info);

            var raid = new Button
            {
                Text = "Raid",
                Disabled = !canFight || !rival.CanBeRaided || attack <= 0,
                TooltipText = !rival.CanBeRaided ? "Still young: protected by the gods." : "Send the checked units against this world's main region.",
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            Guid id = rival.Id;
            raid.Pressed += async () =>
            {
                var result = await _session.Do(new GameAction.Raid(id, ChosenUnits()));
                if (result.Success) await LoadRivals(); // a fallen world is replaced; powers changed
            };
            row.AddChild(raid);
            _rivals.AddChild(row);
        }
    }

    private void RebuildReports(Realm realm)
    {
        foreach (Node child in _reports.GetChildren()) child.QueueFree();
        if (realm.BattleReports.Count == 0)
        {
            _reports.AddChild(Kit.Label("No battles yet.", Kit.Dim, 12));
            return;
        }
        foreach (BattleReport r in Enumerable.Reverse(realm.BattleReports).Take(15))
        {
            bool won = r.YouAttacked == r.AttackerWon;
            string when = r.RealUtc.ToLocalTime().ToString("MMM d, HH:mm");
            string odds = $"Attack {Fmt.Num(r.AttackPower)} vs defence {Fmt.Num(r.DefencePower)}, luck ×{r.Luck:0.00}.";
            _reports.AddChild(Wrapped(Kit.Label($"{when}  ·  {Realm.FormatTick(r.Tick)}\n{BattleSystem.Summary(r)}\n{odds}", won ? Kit.Good : Kit.Bad, 12)));
        }
    }
}
