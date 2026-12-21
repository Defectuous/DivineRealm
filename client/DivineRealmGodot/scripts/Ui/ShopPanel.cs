using DivineRealm.Client.Backends;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// The divine shop: every card in shop.json, filterable by category. Rows are built
/// once (the catalog never changes); Refresh only updates prices, locks and buttons,
/// so the scroll position survives coins ticking up.
/// </summary>
public partial class ShopPanel : VBoxContainer
{
    /// <summary>Raised after "Buy &amp; place" buys a card, with its id, so the map can start placing it.</summary>
    public event Action<string>? PlaceRequested;

    private readonly GameSession _session;
    private readonly Label _coins;
    private readonly List<Row> _rows = [];
    private ItemCategory? _filter;

    // C# vs Python: a `record` is like a frozen @dataclass. This one just groups the
    // controls of one shop row so Refresh can update them.
    private sealed record Row(ShopItemDef Item, Control Root, Label Name, Label Price, Label Note, Button Buy, Button BuyPlace);

    public ShopPanel(GameSession session)
    {
        _session = session;
        AddThemeConstantOverride("separation", 8);

        _coins = Kit.Label("", Kit.Gold, 15);
        AddChild(_coins);

        // Category filter: toggle buttons where only one can be down (a ButtonGroup).
        var filters = new HFlowContainer();
        var group = new ButtonGroup();
        AddFilter(filters, group, "All", null, pressed: true);
        foreach (ItemCategory c in Enum.GetValues<ItemCategory>())
            AddFilter(filters, group, c.ToString(), c, pressed: false);
        AddChild(filters);

        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 6);
        foreach (ShopItemDef item in session.Data.ShopItems)
        {
            Row row = BuildRow(item);
            _rows.Add(row);
            list.AddChild(row.Root);
        }

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(list);
        AddChild(scroll);

        session.Changed += Refresh;
        Refresh();
    }

    private void AddFilter(HFlowContainer box, ButtonGroup group, string text, ItemCategory? category, bool pressed)
    {
        var button = new Button { Text = text, ToggleMode = true, ButtonGroup = group, ButtonPressed = pressed };
        button.Pressed += () =>
        {
            _filter = category;
            Refresh();
        };
        box.AddChild(button);
    }

    private Row BuildRow(ShopItemDef item)
    {
        var root = new HBoxContainer();
        root.AddThemeConstantOverride("separation", 10);

        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        Label name = Kit.Label(item.Name, Kit.Text, 15);
        Label description = Kit.Label(item.Description, Kit.Dim, 12);
        description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Label note = Kit.Label("", Kit.Dim, 11);
        text.AddChild(name);
        text.AddChild(description);
        text.AddChild(note);
        root.AddChild(text);

        Label price = Kit.Label($"{item.Price:N0}", Kit.Gold, 15);
        price.CustomMinimumSize = new Vector2(110, 0);
        price.HorizontalAlignment = HorizontalAlignment.Right;
        root.AddChild(price);

        var buy = new Button { Text = "Buy", CustomMinimumSize = new Vector2(56, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        buy.Pressed += () => _ = _session.Do(new GameAction.Buy(item.Id));
        root.AddChild(buy);

        var buyPlace = new Button { Text = "Buy & place", Visible = Targets.For(item.Category) != PlacementTarget.ArmyUnit, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        buyPlace.Pressed += async () =>
        {
            if ((await _session.Do(new GameAction.Buy(item.Id))).Success)
                PlaceRequested?.Invoke(item.Id);
        };
        root.AddChild(buyPlace);

        return new Row(item, root, name, price, note, buy, buyPlace);
    }

    public void Refresh()
    {
        Realm realm = _session.Realm;
        _coins.Text = $"You have {realm.Coins:N0} coins.";

        foreach (Row row in _rows)
        {
            ShopItemDef item = row.Item;
            row.Root.Visible = _filter is null || item.Category == _filter;

            bool locked = realm.HighestStage < item.MinStage;
            bool affordable = realm.Coins >= item.Price;
            int owned = realm.Inventory.CardCount(item.Id);

            row.Name.AddThemeColorOverride("font_color", locked ? Kit.Dim : Kit.Text);
            row.Price.AddThemeColorOverride("font_color", locked ? Kit.Dim : affordable ? Kit.Gold : Kit.Bad);
            row.Note.Text = locked
                ? $"Needs a {_session.Data.Stage(item.MinStage).Name} settlement"
                : $"{item.Category}, placed on a {Targets.Describe(Targets.For(item.Category))}" + (owned > 0 ? $"   (you own {owned})" : "");
            row.Buy.Disabled = locked || !affordable;
            row.BuyPlace.Disabled = locked || !affordable;
        }
    }
}
