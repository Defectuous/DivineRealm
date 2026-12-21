using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>The strip across the top: realm name, date, coins, faith, believers, speed.</summary>
// C# vs Python: Godot scripts are `partial` classes because Godot's build step generates
// the other half (glue code). You just write your half; no need to think about it further.
public partial class TopBar : PanelContainer
{
    private readonly GameSession _session;
    private readonly Label _name;
    private readonly Label _date, _coins, _faith, _believers, _nextSeason;
    private readonly OptionButton _speed;

    public TopBar(GameSession session)
    {
        _session = session;

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 36);

        _name = Kit.Label("", Kit.Gold, 24);
        _name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _name.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(_name);

        // Tuple deconstruction: `var (box, value) = ...` unpacks like Python's `box, value = ...`.
        (VBoxContainer dateBox, _date) = Kit.Stat("Realm time", Kit.Text);
        _nextSeason = Kit.Label("", Kit.Dim, 11);
        dateBox.AddChild(_nextSeason);
        row.AddChild(dateBox);

        (VBoxContainer coinsBox, _coins) = Kit.Stat("Coins", Kit.Gold);
        row.AddChild(coinsBox);
        (VBoxContainer faithBox, _faith) = Kit.Stat("Faith per day", Kit.Faith);
        row.AddChild(faithBox);
        (VBoxContainer believersBox, _believers) = Kit.Stat("Believers", Kit.Text);
        row.AddChild(believersBox);
        // Speed: a drop-down of the speeds in balance.json, each with its daily cost.
        var speedBox = new VBoxContainer();
        speedBox.AddThemeConstantOverride("separation", 2);
        speedBox.AddChild(Kit.Label("SPEED", Kit.Dim, 11));
        _speed = new OptionButton();
        foreach (var option in session.Data.Balance.SpeedOptions)
            _speed.AddItem(option.CostPerDay == 0 ? $"x{option.Multiplier}  free" : $"x{option.Multiplier}  {option.CostPerDay:N0}/day");
        _speed.ItemSelected += index =>
        {
            int multiplier = _session.Data.Balance.SpeedOptions[(int)index].Multiplier;
            if (!_session.Do((r, d) => Sim.Actions.GodActions.SetSpeed(r, d, multiplier)).Success)
                Refresh(); // refused (e.g. not enough coins): show the real speed again
        };
        speedBox.AddChild(_speed);
        row.AddChild(speedBox);

        AddChild(Kit.Card(row, 14));
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        session.Changed += Refresh;
        Refresh();
    }

    /// <summary>Redraws everything from the realm.</summary>
    public void Refresh()
    {
        Realm realm = _session.Realm;
        double faith = RealmStats.FaithPerDay(realm, _session.Data, ModifierCalculator.Compute(realm, _session.Data));

        _name.Text = realm.DemigodSinceTick is null ? $"The Realm of {realm.Name}" : $"The Realm of {realm.Name}   (Demigod)";
        _date.Text = Realm.FormatTick(realm.Tick);
        _coins.Text = $"{realm.Coins:N0}";
        _faith.Text = Fmt.Num(faith);
        _believers.Text = $"{Fmt.Num(realm.TotalPopulation)}  {_session.Data.Stage(realm.HighestStage).Name}";
        // Selecting from code doesn't fire ItemSelected, so this can't loop.
        _speed.Selected = _session.Data.Balance.SpeedOptions.FindIndex(o => o.Multiplier == realm.SpeedMultiplier);
        UpdateCountdown();
    }

    /// <summary>Only the countdown changes every second; called by Main's timer.</summary>
    public void UpdateCountdown() =>
        _nextSeason.Text = $"next season in {Fmt.Duration(_session.TimeToNextSeason())}";
}
