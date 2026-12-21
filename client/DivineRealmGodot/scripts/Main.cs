using DivineRealm.Client.Map;
using DivineRealm.Client.Ui;
using DivineRealm.Data;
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
    private double _secondTimer;
    private readonly Dictionary<string, string> _args = new();

    // _Ready runs once when the node enters the scene, like __init__ for the scene tree.
    public override void _Ready()
    {
        ParseArgs();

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

        // Right: details of whatever is selected, above the chronicle.
        var side = new VSplitContainer { CustomMinimumSize = new Vector2(480, 0), SizeFlagsHorizontal = SizeFlags.Fill };
        body.AddChild(side);
        _details = new DetailPanel(session) { CustomMinimumSize = new Vector2(0, 430) };
        side.AddChild(_details);
        _chronicle = new ChroniclePanel(session) { SizeFlagsVertical = SizeFlags.ExpandFill };
        side.AddChild(_chronicle);

        // Clicking the map selects; the details panel follows the selection.
        _map.SettlementClicked += Select;
        _map.RegionClicked += Select;

        // Start with the most advanced settlement selected.
        var first = session.Realm.Settlements.OrderByDescending(s => s.Stage).ThenByDescending(s => s.Population).FirstOrDefault();
        Select(first?.Id ?? session.Realm.Regions[0].Id);
    }

    /// <summary>Selects a settlement or region by id (settlement ids start with "s", regions with "r").</summary>
    private void Select(string id)
    {
        if (_map is null || _details is null) return;
        _map.SelectedId = id;
        if (_session!.Realm.FindSettlement(id) is not null) _details.ShowSettlement(id);
        else _details.ShowRegion(id);
        _map.QueueRedraw();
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
