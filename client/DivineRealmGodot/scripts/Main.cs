using DivineRealm.Client.Map;
using DivineRealm.Client.Ui;
using DivineRealm.Data;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Time;
using Godot;

namespace DivineRealm.Client;

/// <summary>
/// Root of the game window. Loads the game data and the realm (or asks for a new one),
/// builds the screen, and keeps realm time flowing while the window is open.
///
/// Optional command-line arguments, given after "--" (handy for testing):
///   --save PATH        use another save file instead of user://realm.json
///   --new NAME         create a new realm with this name if there's no save
///   --advance YEARS    sandbox: run years instantly on startup
///   --select ID        select a settlement or region (s1, r3) on startup
///   --tab N            show tab N on the right (0 details, 1 shop, 2 cards)
///   --buy ITEM         buy one card on startup
///   --place ITEM       start placing a card you own
///   --click ID         act as if that settlement or region was clicked on the map
///   --screenshot PATH  save a PNG of the window after it has drawn, then quit
/// </summary>
public partial class Main : Control
{
    private GameData _data = null!; // C#: "null!" = "set in _Ready, trust me" (no Python equivalent needed)
    private GameSession? _session;
    private TopBar? _topBar;
    private ChroniclePanel? _chronicle;
    private MapView? _map;
    private DetailPanel? _details;
    private TabContainer? _tabs;
    private ShopPanel? _shop;
    private InventoryPanel? _inventory;
    private double _secondTimer;
    private readonly Dictionary<string, string> _args = new();

    // _Ready runs once when the node enters the scene, like __init__ for the scene tree.
    public override void _Ready()
    {
        ParseArgs();
        Theme = Kit.CreateTheme(); // applies to every control in the window

        var background = new ColorRect { Color = Kit.Background };
        background.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(background);

        try
        {
            _data = GameDataLoader.LoadDefault();
        }
        catch (GameDataException ex)
        {
            ShowFatal(ex.Message);
            return;
        }

        string savePath = _args.GetValueOrDefault("save") ?? ProjectSettings.GlobalizePath("user://realm.json");
        _session = GameSession.Load(_data, savePath);

        if (_session is not null) StartGame(isNew: false);
        else if (_args.TryGetValue("new", out string? name)) StartNew(savePath, name);
        else
        {
            var dialog = new NewRealmDialog();
            dialog.Confirmed += chosen =>
            {
                dialog.QueueFree(); // remove the dialog from the scene (and free it)
                StartNew(savePath, chosen);
            };
            AddChild(dialog);
        }

        if (_args.TryGetValue("screenshot", out string? shot)) TakeScreenshotAndQuit(shot);
    }

    private void StartNew(string savePath, string name)
    {
        _session = GameSession.CreateNew(_data, savePath, name);
        StartGame(isNew: true);
    }

    private void StartGame(bool isNew)
    {
        GameSession session = _session!;
        CatchUpResult away = session.CatchUp(); // offline catch-up before showing anything

        BuildScreen(session);

        if (isNew)
        {
            _chronicle!.Note($"The realm of {session.Realm.Name} is born. Your believers' faith becomes coins.", Kit.Good);
        }
        else if (away.Ticks > 0)
        {
            _chronicle!.Note($"Welcome back. While you were away ({Fmt.Duration(away.RealTime)}), {away.Ticks:N0} season(s) passed.", Kit.Gold);
            if (away.Capped) _chronicle.Note($"(Offline time is capped at {_data.Balance.MaxOfflineDays} days.)", Kit.Dim);
            if (away.SpeedCost > 0) _chronicle.Note($"Time speed cost {away.SpeedCost:N0} coins.", Kit.Dim);
        }

        if (_args.TryGetValue("advance", out string? years) && int.TryParse(years, out int y) && y > 0)
            session.AdvanceYears(y);
        if (_args.TryGetValue("select", out string? selectId)) Select(selectId);
        if (_args.TryGetValue("tab", out string? tab) && int.TryParse(tab, out int tabIndex) && _tabs is not null) _tabs.CurrentTab = tabIndex;
        if (_args.TryGetValue("buy", out string? buyId)) session.Do((r, d) => GodActions.Buy(r, d, buyId));
        if (_args.TryGetValue("place", out string? placeId)) BeginPlacement(placeId);
        if (_args.TryGetValue("click", out string? clickId)) OnMapClicked(clickId);
    }

    private void BuildScreen(GameSession session)
    {
        var margin = new MarginContainer();
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (string edge in new[] { "left", "right", "top", "bottom" })
            margin.AddThemeConstantOverride($"margin_{edge}", 12);
        AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        _topBar = new TopBar(session);
        column.AddChild(_topBar);

        var body = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(body);

        // Left: the map of the realm.
        _map = new MapView(session);
        PanelContainer mapCard = Kit.Card(_map, 4);
        mapCard.SizeFlagsHorizontal = SizeFlags.ExpandFill; // the map takes the spare width
        body.AddChild(mapCard);

        // Right: tabs (details / shop / cards) above the chronicle.
        var side = new VSplitContainer { CustomMinimumSize = new Vector2(520, 0), SizeFlagsHorizontal = SizeFlags.Fill };
        body.AddChild(side);

        _tabs = new TabContainer { CustomMinimumSize = new Vector2(0, 470) };
        side.AddChild(_tabs);
        _details = new DetailPanel(session);
        _shop = new ShopPanel(session);
        _inventory = new InventoryPanel(session);
        _tabs.AddChild(_details);
        _tabs.AddChild(PadTab(_shop));
        _tabs.AddChild(PadTab(_inventory));
        _tabs.SetTabTitle(0, "Details");
        _tabs.SetTabTitle(1, "Shop");
        UpdateCardsTabTitle();
        session.Changed += UpdateCardsTabTitle;

        _chronicle = new ChroniclePanel(session) { SizeFlagsVertical = SizeFlags.ExpandFill };
        side.AddChild(_chronicle);

        // Map clicks either select something or, while placing a card, choose its target.
        _map.SettlementClicked += OnMapClicked;
        _map.RegionClicked += OnMapClicked;
        _map.PlacementCancelled += CancelPlacement;
        _shop.PlaceRequested += BeginPlacement;
        _inventory.PlaceRequested += BeginPlacement;

        // Start with the most advanced settlement selected.
        var first = session.Realm.Settlements.OrderByDescending(s => s.Stage).ThenByDescending(s => s.Population).FirstOrDefault();
        Select(first?.Id ?? session.Realm.Regions[0].Id);
    }

    /// <summary>Gives a tab some inner padding (the Details tab has its own card).</summary>
    private static MarginContainer PadTab(Control content)
    {
        var pad = new MarginContainer();
        foreach (string edge in new[] { "left", "right", "top", "bottom" })
            pad.AddThemeConstantOverride($"margin_{edge}", 10);
        pad.AddChild(content);
        return pad;
    }

    private void UpdateCardsTabTitle()
    {
        int count = _inventory?.CardCount ?? 0;
        _tabs?.SetTabTitle(2, count > 0 ? $"Cards ({count})" : "Cards");
    }

    /// <summary>Selects a settlement or region by id and shows it in the Details tab.</summary>
    private void Select(string id)
    {
        if (_map is null || _details is null || _tabs is null) return;
        _map.SelectedId = id;
        if (_session!.Realm.FindSettlement(id) is not null) _details.ShowSettlement(id);
        else _details.ShowRegion(id);
        _tabs.CurrentTab = 0;
        _map.QueueRedraw();
    }

    // ================================================================ Placing cards

    private string? _placingItemId;

    /// <summary>Puts the map into placement mode for a card in the inventory.</summary>
    private void BeginPlacement(string itemId)
    {
        if (_map is null || _session is null) return;
        ShopItemDef item = _session.Data.ShopItemsById[itemId];
        PlacementTarget target = Targets.For(item.Category);
        if (target is PlacementTarget.None or PlacementTarget.ArmyUnit) return; // weapons use the Cards tab

        _placingItemId = itemId;
        _map.BeginPlacement(target, $"Placing {item.Name}: click a {Targets.Describe(target)}.   Right-click or Esc to cancel.");
    }

    private void CancelPlacement()
    {
        _placingItemId = null;
        _map?.EndPlacement();
    }

    private void OnMapClicked(string id)
    {
        if (_placingItemId is null)
        {
            Select(id);
            return;
        }

        string itemId = _placingItemId;
        if (_session!.Do((r, d) => GodActions.Place(r, d, itemId, id)).Success)
        {
            CancelPlacement();
            Select(id); // show where it went
        }
        // On failure (e.g. wrong biome) stay in placement mode; the chronicle says why.
    }

    // Esc cancels placement. _UnhandledInput gets keys no control used.
    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape } && _placingItemId is not null)
        {
            CancelPlacement();
            GetViewport().SetInputAsHandled();
        }
    }

    // _Process runs every frame; delta is the seconds since the last frame.
    public override void _Process(double delta)
    {
        if (_session is null) return;

        _secondTimer += delta;
        if (_secondTimer < 1.0) return; // once a second is plenty
        _secondTimer = 0;

        _session.CatchUp();       // runs any seasons now due (and redraws if so)
        _topBar?.UpdateCountdown();
    }

    // Save when the window is closed.
    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) _session?.Save();
    }

    private void ShowFatal(string message)
    {
        var label = Kit.Label(message, Kit.Bad, 16);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(label);
    }

    /// <summary>Reads "--key value" pairs from the arguments after "--".</summary>
    private void ParseArgs()
    {
        string[] args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i].StartsWith("--")) _args[args[i][2..]] = args[i + 1];
    }

    // C# vs Python: `async` / `await` work like Python's asyncio. ToSignal turns a Godot
    // signal into something you can await, so this waits for frames without blocking.
    private async void TakeScreenshotAndQuit(string path)
    {
        for (int i = 0; i < 5; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(path);
        _session?.Save();
        GetTree().Quit();
    }
}
