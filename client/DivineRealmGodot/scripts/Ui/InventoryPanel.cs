using DivineRealm.Client.Backends;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// Your cards (place them, or sell them back for half price) and resources made by
/// buildings (sell them for coins). Rebuilt whenever the realm changes; it's short.
/// </summary>
public partial class InventoryPanel : ScrollContainer
{
    /// <summary>Raised when the player presses Place on a map card (buildings, livestock, ...).</summary>
    public event Action<string>? PlaceRequested;

    private readonly GameSession _session;
    private readonly VBoxContainer _list;

    public InventoryPanel(GameSession session)
    {
        _session = session;
        HorizontalScrollMode = ScrollMode.Disabled;
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", 6);
        AddChild(_list);

        session.Changed += Rebuild;
        Rebuild();
    }

    /// <summary>Total cards held, for the tab title.</summary>
    public int CardCount => _session.Realm.Inventory.Cards.Values.Sum();

    public void Rebuild()
    {
        // QueueFree removes a node at the end of the frame (safe even mid-signal).
        foreach (Node child in _list.GetChildren()) child.QueueFree();

        Realm realm = _session.Realm;
        GameData data = _session.Data;
        var cards = realm.Inventory.Cards.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        var resources = realm.Inventory.Resources.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();

        if (cards.Count == 0 && resources.Count == 0)
        {
            Label empty = Kit.Label("No cards yet. Buy some in the Shop tab, then place them on the map.", Kit.Dim, 14);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _list.AddChild(empty);
            return;
        }

        if (cards.Count > 0) _list.AddChild(Kit.Label("Cards", Kit.Gold, 16));
        foreach ((string id, int count) in cards)
            _list.AddChild(CardRow(data.ShopItemsById[id], count));

        if (resources.Count > 0)
        {
            _list.AddChild(new HSeparator());
            _list.AddChild(Kit.Label("Resources", Kit.Gold, 16));
        }
        foreach ((string id, long amount) in resources)
            _list.AddChild(ResourceRow(data.ResourcesById[id], amount));
    }

    private Control CardRow(ShopItemDef item, int count)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Begin };
        row.AddThemeConstantOverride("separation", 8);

        PlacementTarget target = Targets.For(item.Category);
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        text.AddChild(Kit.Label($"{count}× {item.Name}", Kit.Text, 15));
        text.AddChild(Kit.Label($"placed on a {Targets.Describe(target)}", Kit.Dim, 11));
        row.AddChild(text);

        if (target == PlacementTarget.ArmyUnit)
        {
            // Weapons go to an army unit, which isn't on the map: pick one from a list.
            var units = new OptionButton { CustomMinimumSize = new Vector2(150, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            foreach (ArmyUnit u in _session.Realm.Army) units.AddItem($"{u.Name} ({u.Count:N0})");
            var equip = new Button { Text = "Equip", Disabled = _session.Realm.Army.Count == 0, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            equip.TooltipText = _session.Realm.Army.Count == 0 ? "You have no army units yet. Place a training card on a settlement." : "";
            equip.Pressed += () =>
            {
                if (units.Selected < 0) return;
                string unitId = _session.Realm.Army[units.Selected].Id;
                _ = _session.Do(new GameAction.Place(item.Id, unitId));
            };
            row.AddChild(units);
            row.AddChild(equip);
        }
        else
        {
            var place = new Button { Text = "Place", SizeFlagsVertical = SizeFlags.ShrinkCenter };
            place.Pressed += () => PlaceRequested?.Invoke(item.Id);
            row.AddChild(place);
        }

        var sell = new Button { Text = $"Sell ({item.Price / 2:N0})", TooltipText = "Sell one card back for half its price.", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        sell.Pressed += () => _ = _session.Do(new GameAction.Sell(item.Id, 1));
        row.AddChild(sell);
        return row;
    }

    private Control ResourceRow(ResourceDef resource, long amount)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Begin };
        row.AddThemeConstantOverride("separation", 8);

        Label name = Kit.Label($"{amount:N0}× {resource.Name}", Kit.Text, 15);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(name);
        row.AddChild(Kit.Label($"{resource.SellPrice:N0} each", Kit.Gold, 13));

        var sellOne = new Button { Text = "Sell 1" };
        sellOne.Pressed += () => _ = _session.Do(new GameAction.Sell(resource.Id, 1));
        row.AddChild(sellOne);

        var sellAll = new Button { Text = $"Sell all ({resource.SellPrice * amount:N0})" };
        sellAll.Pressed += () => _ = _session.Do(new GameAction.Sell(resource.Id, _session.Realm.Inventory.ResourceAmount(resource.Id)));
        row.AddChild(sellAll);
        return row;
    }
}
