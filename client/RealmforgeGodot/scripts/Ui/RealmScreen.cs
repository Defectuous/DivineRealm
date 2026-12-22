using Godot;
using Realmforge.Client.Map;
using Realmforge.Client.Net;
using Realmforge.Sim;
using Realmforge.Sim.Time;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Ui;

/// <summary>
/// The realm screen, laid out like RimWorld: the colony map fills the window, with things
/// floating over it:
///
///   top        resource bar (food, wood, faith, believers · date, speed, boost)
///   below it   the believers' portraits;  messages on the left
///   bottom     the menu bar: Zones, Build, Orders, Work, Chronicle
///   corner     the inspect box for whatever is selected
///
/// The server is the only one that runs the realm. This screen asks it for the zone about
/// once a second and shows the answer; between answers the clock runs on with the same
/// time math (RealmSim.RealmMsBetween) and the map glides pawns along. Player orders go to
/// the server, which answers with the zone after the order.
/// </summary>
public partial class RealmScreen : Control
{
    private const double PollSeconds = 1.0;

    public event Action? SignOut;
    public event Action<string>? SignInExpired;

    private readonly ServerClient _server;
    private RealmSnapshot _realm;
    private ZoneView? _zone;
    private TimeSpan _clockOffset;       // server clock minus this computer's clock
    private double _sincePoll;
    private bool _polling, _boosting;
    private long _requestCounter, _appliedRequest; // ignore answers older than one already shown
    private long _lastLogTick = -1;
    private int _lastLogCount = -1;
    private bool _firstZone = true;
    private Vector2I? _selectedTile;

    // Top bar
    private readonly Label _food = Kit.Label("", 17), _wood = Kit.Label("", 17), _faith = Kit.Label("", 17, Kit.Gold),
        _people = Kit.Label("", 17), _raid = Kit.Label("", 17, Kit.Bad), _date = Kit.Label("", 17), _speed = Kit.Label("", 17);
    private readonly Button _boost;

    // Over the map
    private readonly ZoneMap _map = new();
    private readonly ColonistBar _colonists = new();
    private readonly VBoxContainer _messages = Kit.Column(4);
    private readonly InspectPanel _inspect = new();
    private readonly WorkWindow _work;
    private readonly PanelContainer _chronicle = Kit.GlassPanel(16, 12);
    private readonly RichTextLabel _chronicleText = new() { BbcodeEnabled = true, ScrollFollowing = true, CustomMinimumSize = new Vector2(560, 380) };
    private readonly PanelContainer _menuPopup = Kit.GlassPanel(8, 6);
    private readonly HBoxContainer _menuItems = Kit.Row(6);
    private readonly PanelContainer _toolBanner = Kit.GlassPanel(14, 6);
    private readonly Label _toolText = Kit.Label("", 15);
    private readonly Dictionary<string, Button> _menuButtons = new();
    private string? _openMenu;

    public RealmScreen(ServerClient server, RealmSnapshot realm, string playerName)
    {
        _server = server;
        _realm = realm;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _boost = Kit.FlatButton("", () => _ = StartBoostAsync(), 15);
        _work = new WorkWindow((pawn, work, priority) => _ = OrderAsync(() => _server.SetPriorityAsync(pawn, work, priority), null, null),
            () => _work!.Visible = false);

        // The map fills everything; the rest floats on top.
        _map.SetAnchorsPreset(LayoutPreset.FullRect);
        _map.AreaChosen += OnAreaChosen;
        _map.PawnClicked += id => SelectPawn(id);
        _map.TileClicked += SelectTile;
        _map.CancelPressed += Cancel;
        AddChild(_map);

        AddChild(BuildTopBar());
        AddChild(Kit.Place(_colonists, new Vector2(0.5f, 0), new Vector2(0, 50), GrowDirection.Both, GrowDirection.End));
        _colonists.Chosen += (id, jump) => SelectPawn(id, jump);
        AddChild(Kit.Place(_messages, new Vector2(0, 0), new Vector2(12, 132), GrowDirection.End, GrowDirection.End));
        AddChild(Kit.Place(_inspect, new Vector2(0, 1), new Vector2(10, -56), GrowDirection.End, GrowDirection.Begin));
        AddChild(BuildBottomBar(playerName, server.BaseUrl));

        _menuPopup.AddChild(_menuItems);
        _menuPopup.Visible = false;
        AddChild(Kit.Place(_menuPopup, new Vector2(0, 1), new Vector2(10, -54), GrowDirection.End, GrowDirection.Begin));

        _toolBanner.AddChild(_toolText);
        _toolBanner.Visible = false;
        AddChild(Kit.Place(_toolBanner, new Vector2(0.5f, 1), new Vector2(0, -60), GrowDirection.Both, GrowDirection.Begin));

        AddChild(Kit.Place(_work, new Vector2(0.5f, 0.5f), Vector2.Zero, GrowDirection.Both, GrowDirection.Both));
        BuildChronicle();
        AddChild(Kit.Place(_chronicle, new Vector2(0.5f, 0.5f), Vector2.Zero, GrowDirection.Both, GrowDirection.Both));

        AcceptRealm(realm);
        _ = PollAsync(); // first map straight away
    }

    // ---------------------------------------------------------------- layout

    private PanelContainer BuildTopBar()
    {
        var bar = new PanelContainer();
        bar.AddThemeStyleboxOverride("panel", Kit.Glass(14, 6));
        bar.SetAnchorsPreset(LayoutPreset.TopWide);
        HBoxContainer row = Kit.Row(18);
        bar.AddChild(row);

        row.AddChild(Resource(Tiles.Icon(Tiles.SheetPath, Tiles.Food), _food, "Food (meals in storage)"));
        row.AddChild(Resource(Tiles.Icon(Tiles.SheetPath, Tiles.Wood), _wood, "Wood"));
        row.AddChild(Resource(Tiles.Icon(Tiles.SheetPath, Tiles.Shrine), _faith, "Faith from your believers' prayers"));
        row.AddChild(Resource(Tiles.Icon(Tiles.CharacterPath, Tiles.People[0]), _people, "Believers"));
        row.AddChild(_raid);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        row.AddChild(_date);
        row.AddChild(_speed);
        row.AddChild(_boost);
        foreach (Label l in new[] { _raid, _date, _speed }) l.VerticalAlignment = VerticalAlignment.Center;
        return bar;
    }

    private static HBoxContainer Resource(Texture2D icon, Label value, string tooltip)
    {
        HBoxContainer box = Kit.Row(6);
        box.TooltipText = tooltip;
        box.AddChild(new TextureRect
        {
            Texture = icon, CustomMinimumSize = new Vector2(28, 28), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest,
        });
        value.VerticalAlignment = VerticalAlignment.Center;
        box.AddChild(value);
        return box;
    }

    private PanelContainer BuildBottomBar(string playerName, string serverUrl)
    {
        var bar = new PanelContainer();
        bar.AddThemeStyleboxOverride("panel", Kit.Glass(10, 5));
        bar.SetAnchorsPreset(LayoutPreset.BottomWide);
        bar.GrowVertical = GrowDirection.Begin;
        HBoxContainer row = Kit.Row(6);
        bar.AddChild(row);

        foreach (string menu in new[] { "Zones", "Build", "Orders" })
        {
            Button b = Sized(Kit.FlatButton(menu, () => ToggleMenu(menu)), 110);
            _menuButtons[menu] = b;
            row.AddChild(b);
        }
        row.AddChild(new VSeparator());
        row.AddChild(Sized(Kit.FlatButton("Work", () => ToggleWindow(_work)), 110));
        row.AddChild(Sized(Kit.FlatButton("Chronicle", () => ToggleWindow(_chronicle)), 120));
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        Label help = Kit.Label("WASD pan · wheel zoom · F fit · right-click cancel", 13, Kit.Dim);
        help.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(help);
        Button signOut = Kit.FlatButton("Sign out", () => SignOut?.Invoke(), 14);
        signOut.TooltipText = $"Signed in as {playerName} on {serverUrl}";
        row.AddChild(signOut);
        return bar;
    }

    private static Button Sized(Button b, int width)
    {
        b.CustomMinimumSize = new Vector2(width, 36);
        return b;
    }

    private void BuildChronicle()
    {
        VBoxContainer column = Kit.Column(8);
        HBoxContainer header = Kit.Row(12);
        Label title = Kit.Label("Chronicle", 22, Kit.Gold);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(Kit.FlatButton("Close", () => _chronicle.Visible = false));
        column.AddChild(header);
        _chronicleText.AddThemeFontSizeOverride("normal_font_size", 15);
        column.AddChild(_chronicleText);
        _chronicle.AddChild(column);
        _chronicle.Visible = false;
    }

    // ---------------------------------------------------------------- menus and tools

    private static readonly Dictionary<string, (MapTool Tool, string Text)[]> Menus = new()
    {
        ["Zones"] = [(MapTool.Farm, "Growing zone"), (MapTool.ClearFarm, "Remove zone")],
        ["Build"] = [(MapTool.Wall, $"Wall ({ZoneRules.WoodFor(Structure.Wall)} wood)"), (MapTool.Bed, $"Bed ({ZoneRules.WoodFor(Structure.Bed)} wood)")],
        ["Orders"] = [(MapTool.Remove, "Cancel / deconstruct")],
    };

    private void ToggleMenu(string menu)
    {
        if (_openMenu == menu) { CloseMenu(); return; }
        _openMenu = menu;
        foreach (Node child in _menuItems.GetChildren()) child.QueueFree();
        foreach ((MapTool tool, string text) in Menus[menu])
            _menuItems.AddChild(Sized(Kit.FlatButton(text, () => { SetTool(tool); CloseMenu(); }), 180));
        _menuPopup.OffsetLeft = _menuPopup.OffsetRight = _menuButtons[menu].Position.X + 10;
        _menuPopup.Visible = true;
        _inspect.Visible = false; // they share the bottom-left corner
    }

    private void CloseMenu()
    {
        _openMenu = null;
        _menuPopup.Visible = false;
        RefreshSelection();
    }

    private static void ToggleWindow(Control window) => window.Visible = !window.Visible;

    private void SetTool(MapTool tool)
    {
        _map.Tool = tool;
        _map.CancelDrag();
        _toolBanner.Visible = tool != MapTool.Select;
        _toolText.Text = tool switch
        {
            MapTool.Farm => "Growing zone: drag over open ground. Farmers sow it and harvest the crops.",
            MapTool.ClearFarm => "Remove zone: drag over farmland to stop growing there.",
            MapTool.Wall => $"Wall: drag to plan walls ({ZoneRules.WoodFor(Structure.Wall)} wood each). Builders fetch the wood and raise them.",
            MapTool.Bed => $"Bed: drag to plan beds ({ZoneRules.WoodFor(Structure.Bed)} wood each). Believers rest better in beds.",
            MapTool.Remove => "Cancel / deconstruct: drag over plans to cancel them, or over walls and beds to take them down.",
            _ => "",
        } + "   Right-click to stop.";
    }

    /// <summary>Right-click or Escape: close the most recent thing, one step at a time.</summary>
    private void Cancel()
    {
        if (_openMenu is not null) CloseMenu();
        else if (_map.Tool != MapTool.Select) SetTool(MapTool.Select);
        else if (_work.Visible) _work.Visible = false;
        else if (_chronicle.Visible) _chronicle.Visible = false;
        else SelectPawn(null);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.Escape: Cancel(); break;
            case Key.F: _map.FitAll(); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    // ---------------------------------------------------------------- selection

    private void SelectPawn(int? pawnId, bool jump = false)
    {
        _map.SelectedPawn = pawnId;
        _map.SelectedTile = _selectedTile = null;
        if (_zone?.Pawns.FirstOrDefault(p => p.Id == pawnId) is { } pawn && jump) _map.CenterOn(pawn.X, pawn.Y);
        RefreshSelection();
    }

    private void SelectTile(Vector2I tile)
    {
        _map.SelectedPawn = null;
        _map.SelectedTile = _selectedTile = tile;
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        if (_zone is not { } z) return;
        PawnView? pawn = z.Pawns.FirstOrDefault(p => p.Id == _map.SelectedPawn);
        if (pawn is null && _map.SelectedPawn is not null) _map.SelectedPawn = null; // they died or left
        if (_openMenu is not null) _inspect.ShowNothing();
        else if (pawn is not null) _inspect.ShowPawn(pawn);
        else if (_selectedTile is { } t) _inspect.ShowTile(z, t.X, t.Y);
        else _inspect.ShowNothing();
        _colonists.ShowPawns(z.Pawns, _map.SelectedPawn);
    }

    /// <summary>For the --select and --zoom test flags: selects the first believer, optionally zoomed in on them.</summary>
    public void TestSelectFirst(float zoom)
    {
        if (_zone is { Pawns.Count: > 0 } z)
        {
            if (zoom > 0) _map.SetZoom(zoom);
            SelectPawn(z.Pawns[0].Id, jump: zoom > 0);
        }
        else GetTree().CreateTimer(0.5).Timeout += () => TestSelectFirst(zoom); // map not loaded yet: try again shortly
    }

    /// <summary>For the --open test flag: opens the Work or Chronicle window, or a menu.</summary>
    public void TestOpen(string what)
    {
        if (what == "work") _work.Visible = true;
        else if (what == "chronicle") _chronicle.Visible = true;
        else if (Menus.ContainsKey(what)) ToggleMenu(what);
    }

    // ---------------------------------------------------------------- server traffic

    public override void _Process(double delta)
    {
        UpdateClock();
        _sincePoll += delta;
        if (_sincePoll >= PollSeconds) _ = PollAsync();
    }

    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        _sincePoll = 0;
        long request = ++_requestCounter;
        try { Apply(await _server.GetZoneAsync(), request); }
        catch (ServerException e) { Fail(e); }
        finally { _polling = false; }
    }

    /// <summary>Sends an order; the server answers with the zone after the order.</summary>
    private async Task OrderAsync(Func<Task<ZoneSnapshot>> send, string? done, string? nothing)
    {
        long request = ++_requestCounter;
        try
        {
            ZoneSnapshot result = await send();
            Apply(result, request);
            string? message = result.Changed > 0 ? done : nothing;
            if (message is not null) Message(string.Format(message, result.Changed), result.Changed > 0 ? Kit.Text : Kit.Dim);
        }
        catch (ServerException e) { Fail(e); }
    }

    private void OnAreaChosen(MapTool tool, TileRect area)
    {
        _ = tool switch
        {
            MapTool.Farm => OrderAsync(() => _server.SetFarmAsync(area, true), "Growing zone: {0} tiles added.", "Nothing to grow on there: crops need open soil, grass or sand."),
            MapTool.ClearFarm => OrderAsync(() => _server.SetFarmAsync(area, false), "Growing zone: {0} tiles removed.", "There was no growing zone there."),
            MapTool.Wall => OrderAsync(() => _server.BuildAsync("wall", area), "Planned {0} walls.", "Walls can't go there (water, trees, or something already built)."),
            MapTool.Bed => OrderAsync(() => _server.BuildAsync("bed", area), "Planned {0} beds.", "Beds can't go there (water, trees, or something already built)."),
            MapTool.Remove => OrderAsync(() => _server.RemoveAsync(area), "Removed {0} things.", "Nothing to cancel or take down there."),
            _ => Task.CompletedTask,
        };
    }

    /// <summary>Shows a server answer, unless a newer one is already on screen.</summary>
    private void Apply(ZoneSnapshot snapshot, long request)
    {
        if (request < _appliedRequest) return;
        _appliedRequest = request;
        AcceptRealm(snapshot.Realm);
        ZoneView z = _zone = snapshot.Zone;
        _map.ShowZone(z);

        _food.Text = z.Food.ToString("#,0");
        _wood.Text = z.Wood.ToString("#,0");
        _people.Text = z.Pawns.Count.ToString();
        _raid.Text = z.Raid ? "⚠ Wolf raid!" : "";
        RefreshSelection();
        _work.ShowPawns(z.Pawns);
        UpdateLog(z);
    }

    private void AcceptRealm(RealmSnapshot realm)
    {
        _realm = realm;
        _clockOffset = realm.ServerTimeUtc - DateTime.UtcNow; // ignores network delay; fine for a display
        _faith.Text = $"{Kit.Number(realm.Faith)}  (+{Kit.Number(realm.FaithPerDay)}/day)";
    }

    // ---------------------------------------------------------------- chronicle and messages

    private void UpdateLog(ZoneView zone)
    {
        long lastTick = zone.Log.Count > 0 ? zone.Log[^1].Tick : -1;
        if (lastTick == _lastLogTick && zone.Log.Count == _lastLogCount) return;

        // New entries since the last update also pop up as messages (not the backlog on first load).
        if (!_firstZone)
            foreach (LogEntry entry in zone.Log.Where(e => e.Tick > _lastLogTick))
                Message(entry.Text, Colour(entry.Kind));
        _firstZone = false;
        (_lastLogTick, _lastLogCount) = (lastTick, zone.Log.Count);

        var text = new System.Text.StringBuilder();
        foreach (LogEntry entry in zone.Log)
        {
            RealmDate date = Calendar.DateAt(entry.Tick * ZoneRules.MsPerTick);
            int hour = (int)(entry.Tick % ZoneRules.TicksPerDay / ZoneRules.TicksPerHour);
            text.Append($"[color=#9a968c]Year {date.Year}, {date.Season} {date.DayOfSeason}, {hour:00}:00[/color]   [color=#{Colour(entry.Kind).ToHtml(false)}]{entry.Text.Replace("[", "[lb]")}[/color]\n");
        }
        _chronicleText.Text = text.ToString();
    }

    private static Color Colour(LogKind kind) => kind switch { LogKind.Good => Kit.Good, LogKind.Bad => Kit.Bad, _ => Kit.Text };

    /// <summary>A message in the top-left that fades away after a few seconds.</summary>
    private void Message(string text, Color colour)
    {
        PanelContainer box = Kit.GlassPanel(10, 4);
        box.AddChild(Kit.Label(text, 15, colour));
        _messages.AddChild(box);
        while (_messages.GetChildCount() > 6) _messages.GetChild(0).Free();
        Tween fade = box.CreateTween();
        fade.TweenInterval(7);
        fade.TweenProperty(box, "modulate:a", 0.0, 1.5);
        fade.TweenCallback(Callable.From(box.QueueFree));
    }

    // ---------------------------------------------------------------- clock and boost

    /// <summary>Works out where the realm clock is right now from the last snapshot.</summary>
    private void UpdateClock()
    {
        DateTime serverNow = DateTime.UtcNow + _clockOffset;
        if (serverNow < _realm.ServerTimeUtc) serverNow = _realm.ServerTimeUtc;
        long realmMs = _realm.RealmMs + RealmSim.RealmMsBetween(_realm.ServerTimeUtc, serverNow, _realm.BoostEndsUtc);
        RealmDate date = Calendar.DateAt(realmMs);
        bool boosted = _realm.BoostEndsUtc is { } end && serverNow < end;

        int minutes = (int)(date.DayProgress * 24 * 60);
        _date.Text = $"Year {date.Year} · {date.Season} {date.DayOfSeason} · {minutes / 60:00}:{minutes % 60:00}";

        if (boosted)
        {
            _speed.Text = $"▶▶ 10×  {Kit.Duration(_realm.BoostEndsUtc!.Value - serverNow)}";
            _speed.AddThemeColorOverride("font_color", Kit.Boost);
        }
        else
        {
            _speed.Text = "▶ 1×";
            _speed.AddThemeColorOverride("font_color", Kit.Text);
        }
        int left = _realm.BoostsLeftToday;
        _boost.Text = boosted ? "Boosted" : left > 0 ? $"Boost 10× ({left})" : "No boosts left";
        _boost.TooltipText = "Run time 10× faster for 2 hours. Up to 6 a day.";
        _boost.Disabled = boosted || left <= 0 || _boosting;
    }

    /// <summary>
    /// An ad boost. There are no real ads yet, so the button grants it straight away; the ad
    /// network comes in a later step.
    /// </summary>
    private async Task StartBoostAsync()
    {
        if (_boosting) return;
        _boosting = true;
        try
        {
            AcceptRealm(await _server.StartBoostAsync());
            Message("Boost started: time runs 10× faster for 2 hours.", Kit.Boost);
        }
        catch (ServerException e) { Fail(e); }
        finally { _boosting = false; }
    }

    /// <summary>For the --boost test flag.</summary>
    public void TestBoost() => _ = StartBoostAsync();

    private void Fail(ServerException e)
    {
        if (e.Status == System.Net.HttpStatusCode.Unauthorized) SignInExpired?.Invoke(e.Message);
        else Message(e.Message, Kit.Bad); // e.g. the server is briefly down: keep showing the last state
    }
}
