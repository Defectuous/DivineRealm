using DivineRealm.Client.Backends;
using DivineRealm.Client.Map;
using DivineRealm.Client.Net;
using DivineRealm.Client.Ui;
using DivineRealm.Data;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using Godot;

namespace DivineRealm.Client;

/// <summary>
/// Root of the game window. Loads the game data, shows the start screen (online or
/// offline), opens the realm through the chosen backend, builds the screen, and keeps
/// realm time flowing while the window is open.
///
/// Optional command-line arguments, given after "--" (handy for testing):
///   --save PATH        play offline with this save file (skips the start screen)
///   --new NAME         create a realm with this name if there's none (offline unless --online)
///   --online URL       play online on this server (skips the start screen)
///   --dev-login NAME   with --online: sign in with the development login
///   --advance YEARS    sandbox (offline): run years instantly on startup
///   --select ID        select a settlement or region (s1, r3) on startup
///   --tab N            show tab N on the right (0 details, 1 shop, 2 cards, 3 commands, 4 realm)
///   --tab-after N      the same, applied after the other test actions
///   --buy ITEM         buy one card on startup
///   --place ITEM       start placing a card you own
///   --speed X          set the time speed (x1, x2, ...)
///   --command ID       issue a divine command (then --click picks its target)
///   --click ID         act as if that settlement or region was clicked on the map
///   --screenshot PATH  save a PNG of the window once it's ready, then quit
///   --delay SECONDS    with --screenshot: wait this much longer first
///   --zoom FACTOR      zoom the map in (1 = whole realm), centred
///   --announce         show the "new season" banner and message (to test them)
/// </summary>
public partial class Main : Control
{
    private const string DefaultServer = "http://localhost:5248";

    private GameData _data = null!; // C#: "null!" = "set in _Ready, trust me" (no Python equivalent needed)
    private GameSession? _session;
    private TopBar? _topBar;
    private ChroniclePanel? _chronicle;
    private MapView? _map;
    private DetailPanel? _details;
    private TabContainer? _tabs;
    private ShopPanel? _shop;
    private InventoryPanel? _inventory;
    private CommandsPanel? _commands;
    private RealmPanel? _realmPanel;
    private Control? _overlay;     // the start screen or new-realm dialog, while shown
    private double _secondTimer;
    private bool _readyForScreenshot;
    private readonly Dictionary<string, string> _args = new();

    private static string UserPath(string file) => ProjectSettings.GlobalizePath($"user://{file}");

    // _Ready runs once when the node enters the scene, like __init__ for the scene tree.
    public override void _Ready()
    {
        ParseArgs();
        Theme = Kit.CreateTheme(); // applies to every control in the window

        var background = new ColorRect { Color = Kit.Background };
        background.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(background);

        if (_args.TryGetValue("screenshot", out string? shot)) TakeScreenshotAndQuit(shot);

        try
        {
            _data = GameDataLoader.LoadDefault();
        }
        catch (GameDataException ex)
        {
            ShowFatal(ex.Message);
            return;
        }

        if (_args.TryGetValue("online", out string? url)) OpenOnlineFromArgs(url);
        else if (_args.ContainsKey("save") || _args.ContainsKey("new")) OpenOffline();
        else ShowStartScreen();
    }

    // ================================================================ Choosing where the realm lives

    private void ShowStartScreen()
    {
        var start = new StartScreen(DefaultServer, UserPath("account.json"));
        start.OfflineChosen += OpenOffline;
        start.SignedIn += (client, _) => OpenOnline(client);
        ShowOverlay(start);
    }

    /// <summary>Offline: the realm in a save file on this computer.</summary>
    private void OpenOffline()
    {
        string savePath = _args.GetValueOrDefault("save") ?? UserPath("realm.json");
        if (LocalBackend.Open(_data, savePath) is { } existing)
        {
            StartGame(existing, isNew: false);
        }
        else if (_args.TryGetValue("new", out string? name))
        {
            StartGame(LocalBackend.Create(_data, savePath, name), isNew: true);
        }
        else
        {
            var dialog = new NewRealmDialog();
            dialog.Confirmed += chosen => StartGame(LocalBackend.Create(_data, savePath, chosen), isNew: true);
            ShowOverlay(dialog);
        }
    }

    /// <summary>Test path: --online URL [--dev-login NAME], or the saved sign-in for that server.</summary>
    private async void OpenOnlineFromArgs(string url)
    {
        try
        {
            var client = new ServerClient(url);
            if (_args.TryGetValue("dev-login", out string? name)) client.SetToken(await client.DevLoginAsync(name));
            else if (AccountStore.Load(UserPath("account.json")) is { } saved && saved.ServerUrl == client.BaseUrl) client.SetToken(saved.Token);
            OpenOnline(client);
        }
        catch (ServerException ex)
        {
            ShowFatal(ex.Message);
        }
    }

    /// <summary>Online: the realm lives on the server. Load it, or found one if this account has none.</summary>
    private async void OpenOnline(ServerClient client)
    {
        var backend = new OnlineBackend(client);
        try
        {
            if (await backend.TryLoadAsync() is { } reply)
            {
                StartGame(backend, reply, isNew: false);
                return;
            }

            if (_args.TryGetValue("new", out string? name))
            {
                StartGame(backend, await backend.CreateAsync(name), isNew: true);
                return;
            }

            var dialog = new NewRealmDialog();
            dialog.Confirmed += async chosen =>
            {
                try
                {
                    StartGame(backend, await backend.CreateAsync(chosen), isNew: true);
                }
                catch (ServerException ex)
                {
                    ShowFatal(ex.Message);
                }
            };
            ShowOverlay(dialog);
        }
        catch (ServerException ex)
        {
            ShowFatal(ex.Message);
        }
    }

    /// <summary>Shows a full-window screen (start screen, dialog), replacing the previous one.</summary>
    private void ShowOverlay(Control overlay)
    {
        _overlay?.QueueFree();
        _overlay = overlay;
        AddChild(overlay);
        _readyForScreenshot = true;
    }

    // ================================================================ Starting the game

    private async void StartGame(LocalBackend backend, bool isNew) => StartGame(backend, await backend.LoadAsync(), isNew);

    private async void StartGame(IRealmBackend backend, BackendReply first, bool isNew)
    {
        _overlay?.QueueFree(); // remove the start screen / dialog
        _overlay = null;

        var session = new GameSession(_data, backend, first);
        _session = session;
        BuildScreen(session);

        if (isNew)
        {
            _chronicle!.Note($"The realm of {session.Realm.Name} is born. Your believers' faith becomes coins.", Kit.Good);
        }
        else if (first.Ticks > 0)
        {
            _chronicle!.Note($"Welcome back. While you were away ({Fmt.Duration(first.RealTime)}), {first.Ticks:N0} season(s) passed.", Kit.Gold);
            if (first.Capped) _chronicle.Note($"(Catch-up is capped at {_data.Balance.MaxOfflineDays} days or {_data.Balance.MaxCatchUpSeasons:N0} seasons; the rest was skipped.)", Kit.Dim);
            if (first.SpeedCost > 0) _chronicle.Note($"Faster time used {first.SpeedCost:N0} coins of faith.", Kit.Dim);
        }

        session.ConnectionProblem += message => _chronicle?.Note(message, Kit.Bad);

        // When a new season arrives while playing, announce it on the map and in the chronicle.
        // (On load, "Welcome back" already says how much time passed.)
        long lastTick = session.Realm.Tick;
        session.Changed += () =>
        {
            Sim.Models.Realm realm = session.Realm;
            if (realm.Tick <= lastTick) return;
            lastTick = realm.Tick;
            _map?.AnnounceSeason(realm.Season);
            _chronicle?.Note(Kit.SeasonText(realm.Season).Sentence, Kit.SeasonColor(realm.Season));
        };

        // Test arguments, in order. Online each one waits for the server's answer.
        if (_args.TryGetValue("select", out string? selectId)) Select(selectId);
        if (_args.ContainsKey("announce"))
        {
            _map?.AnnounceSeason(session.Realm.Season);
            _chronicle?.Note(Kit.SeasonText(session.Realm.Season).Sentence, Kit.SeasonColor(session.Realm.Season));
        }
        if (_args.TryGetValue("zoom", out string? zoom) && float.TryParse(zoom, System.Globalization.CultureInfo.InvariantCulture, out float z)) _map?.ZoomCenter(z);
        if (_args.TryGetValue("tab", out string? tab) && int.TryParse(tab, out int tabIndex) && _tabs is not null) _tabs.CurrentTab = tabIndex;
        if (_args.TryGetValue("buy", out string? buyId)) await session.Do(new GameAction.Buy(buyId));
        if (_args.TryGetValue("place", out string? placeId)) BeginPlacement(placeId);
        if (_args.TryGetValue("speed", out string? speedText) && int.TryParse(speedText, out int speed)) await session.Do(new GameAction.Speed(speed));
        if (_args.TryGetValue("command", out string? commandId)) await BeginCommand(commandId);
        if (_args.TryGetValue("click", out string? clickId)) await HandleMapClick(clickId);
        if (_args.TryGetValue("advance", out string? years) && int.TryParse(years, out int y) && y > 0)
            session.AdvanceYears(y);
        if (_args.TryGetValue("tab-after", out string? tabAfter) && int.TryParse(tabAfter, out int tabAfterIndex) && _tabs is not null) _tabs.CurrentTab = tabAfterIndex;

        _readyForScreenshot = true;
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

        // Right: tabs (details / shop / cards / commands / realm) above the chronicle.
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
        _commands = new CommandsPanel(session);
        _realmPanel = new RealmPanel(session);
        _tabs.AddChild(PadTab(_commands));
        _tabs.AddChild(PadTab(_realmPanel));
        _tabs.AddChild(PadTab(new RivalsPanel(session)));
        _tabs.SetTabTitle(0, "Details");
        _tabs.SetTabTitle(1, "Shop");
        _tabs.SetTabTitle(3, "Commands");
        _tabs.SetTabTitle(4, "Realm");
        _tabs.SetTabTitle(5, "Rivals");
        UpdateCardsTabTitle();
        session.Changed += UpdateCardsTabTitle;

        _chronicle = new ChroniclePanel(session) { SizeFlagsVertical = SizeFlags.ExpandFill };
        side.AddChild(_chronicle);

        // Map clicks either select something or, while placing a card, choose its target.
        _map.SettlementClicked += OnMapClicked;
        _map.RegionClicked += OnMapClicked;
        _map.PlacementCancelled += CancelPick;
        _commands.CommandRequested += id => _ = BeginCommand(id);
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

    // ================================================================ Picking a target on the map

    // While the player is choosing where a card or command goes, this holds what to do
    // with the chosen region/settlement id. null = normal clicking (selection).
    // C# vs Python: Func<string, Task<ActionResult>> is Callable[[str], Awaitable[ActionResult]].
    private Func<string, Task<ActionResult>>? _pendingAction;

    /// <summary>
    /// Asks the player to click a target on the map, then runs <paramref name="act"/> on it.
    /// Used for placing cards and for commands aimed at a region or settlement.
    /// </summary>
    private void PickTarget(PlacementTarget target, string what, Func<string, Task<ActionResult>> act)
    {
        if (_map is null) return;
        _pendingAction = act;
        _map.BeginPlacement(target, $"{what}: click a {Targets.Describe(target)}.   Right-click or Esc to cancel.");
    }

    /// <summary>Starts placing a card from the inventory.</summary>
    private void BeginPlacement(string itemId)
    {
        if (_session is null) return;
        ShopItemDef item = _session.Data.ShopItemsById[itemId];
        PlacementTarget target = Targets.For(item.Category);
        if (target is PlacementTarget.None or PlacementTarget.ArmyUnit) return; // weapons use the Cards tab

        PickTarget(target, $"Placing {item.Name}", targetId => _session.Do(new GameAction.Place(itemId, targetId)));
    }

    /// <summary>Issues a divine command, first asking for its target if it needs one.</summary>
    private async Task BeginCommand(string commandId)
    {
        if (_session is null) return;
        CommandDef command = _session.Data.CommandsById[commandId];
        PlacementTarget target = command.Target switch
        {
            CommandTarget.Region => PlacementTarget.Region,
            CommandTarget.Settlement => PlacementTarget.Settlement,
            _ => PlacementTarget.None,
        };

        if (target == PlacementTarget.None)
            await _session.Do(new GameAction.Command(commandId, null)); // realm-wide: just do it
        else
            PickTarget(target, $"Command \"{command.Name}\"", targetId => _session.Do(new GameAction.Command(commandId, targetId)));
    }

    private void CancelPick()
    {
        _pendingAction = null;
        _map?.EndPlacement();
    }

    private void OnMapClicked(string id) => _ = HandleMapClick(id);

    private async Task HandleMapClick(string id)
    {
        if (_pendingAction is null)
        {
            Select(id);
            return;
        }

        if ((await _pendingAction(id)).Success)
        {
            CancelPick();
            Select(id); // show where it went
        }
        // On failure (e.g. wrong biome) stay in picking mode; the chronicle says why.
    }

    // Esc cancels picking. _UnhandledInput gets keys no control used.
    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape } && _pendingAction is not null)
        {
            CancelPick();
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

        _session.Tick();          // fetches the realm when a season is due (and redraws)
        _topBar?.UpdateCountdown();
    }

    // Save when the window is closed (offline only; online the server already has it).
    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) _session?.Save();
    }

    private void ShowFatal(string message)
    {
        var label = Kit.Label(message, Kit.Bad, 16);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.SetAnchorsPreset(LayoutPreset.FullRect);
        ShowOverlay(label);
    }

    /// <summary>Reads "--key value" pairs from the arguments after "--".</summary>
    private void ParseArgs()
    {
        string[] args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            // "--key value", or a bare "--flag" (followed by another --option or nothing).
            bool hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--");
            _args[args[i][2..]] = hasValue ? args[i + 1] : "";
        }
    }

    // C# vs Python: `async` / `await` work like Python's asyncio. ToSignal turns a Godot
    // signal into something you can await, so this waits for frames without blocking.
    private async void TakeScreenshotAndQuit(string path)
    {
        // Wait until the screen is built (online that takes server round trips), at most 30 s.
        // Timed by the clock, not by frames: without vsync, frames can fly by at 1000/s.
        ulong deadline = Time.GetTicksMsec() + 30_000;
        while (!_readyForScreenshot && Time.GetTicksMsec() < deadline)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        for (int i = 0; i < 5; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (_args.TryGetValue("delay", out string? delay) && double.TryParse(delay, out double seconds))
            await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
        GetViewport().GetTexture().GetImage().SavePng(path);
        _session?.Save();
        GetTree().Quit();
    }
}
