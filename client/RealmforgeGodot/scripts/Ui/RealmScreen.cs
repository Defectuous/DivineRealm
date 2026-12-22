using Godot;
using Realmforge.Client.Map;
using Realmforge.Client.Net;
using Realmforge.Sim;
using Realmforge.Sim.Time;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Ui;

/// <summary>
/// The realm screen: a top bar (date, faith, stores, speed and boost), the colony map, and a
/// side panel with the tools, the believers and the chronicle.
///
/// The server is the only one that runs the realm. This screen asks it for the zone about
/// once a second and shows the answer; between answers the clock runs on with the same
/// time math (RealmSim.RealmMsBetween) and the map glides pawns along. Player orders (mark a
/// field, place walls, set priorities) go to the server, which answers with the new zone.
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

    // Top bar
    private readonly Label _name = Kit.Label("", 22, Kit.Gold);
    private readonly Label _date = Kit.Label("", 17);
    private readonly ProgressBar _dayBar = Kit.Bar();
    private readonly Label _faith = Kit.Label("", 17, Kit.Gold);
    private readonly Label _people = Kit.Label("", 17);
    private readonly Label _stores = Kit.Label("", 17);
    private readonly Label _raid = Kit.Label("", 17, Kit.Bad);
    private readonly Label _speed = Kit.Label("", 17);
    private readonly Button _boost;

    // Map and side panel
    private readonly ZoneMap _map = new();
    private readonly Dictionary<MapTool, Button> _toolButtons = new();
    private readonly Label _toolHint = Kit.Label("", 14, Kit.Dim);
    private readonly VBoxContainer _pawnList = Kit.Column(2);
    private readonly List<Button> _pawnButtons = new();
    private readonly PawnPanel _pawnPanel;
    private readonly RichTextLabel _log = new() { BbcodeEnabled = true, ScrollFollowing = true };
    private readonly Label _status = Kit.Label("", 14, Kit.Dim);

    public RealmScreen(ServerClient server, RealmSnapshot realm, string playerName)
    {
        _server = server;
        _realm = realm;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _boost = Kit.Button("", () => _ = StartBoostAsync());
        _pawnPanel = new PawnPanel((pawn, work, priority) => _ = OrderAsync(() => _server.SetPriorityAsync(pawn, work, priority), null, null));

        var root = new MarginContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (string side in new[] { "left", "right", "top", "bottom" }) root.AddThemeConstantOverride($"margin_{side}", 8);
        AddChild(root);
        VBoxContainer page = Kit.Column(8);
        root.AddChild(page);

        // ---- top bar ----
        HBoxContainer top = Kit.Row(22);
        top.AddChild(_name);
        VBoxContainer dateBox = Kit.Column(2);
        dateBox.AddChild(_date);
        _dayBar.CustomMinimumSize = new Vector2(220, 6);
        dateBox.AddChild(_dayBar);
        top.AddChild(dateBox);
        top.AddChild(_faith);
        top.AddChild(_people);
        top.AddChild(_stores);
        top.AddChild(_raid);
        var spacer = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        top.AddChild(spacer);
        top.AddChild(_speed);
        top.AddChild(_boost);
        foreach (Label l in new[] { _name, _faith, _people, _stores, _raid, _speed }) l.VerticalAlignment = VerticalAlignment.Center;
        page.AddChild(top);

        // ---- map + side panel ----
        HBoxContainer middle = Kit.Row(8);
        middle.SizeFlagsVertical = SizeFlags.ExpandFill;
        _map.SizeFlagsVertical = SizeFlags.ExpandFill;
        _map.AreaChosen += OnAreaChosen;
        _map.PawnClicked += id => Select(id);

        // Left: the map, with the chronicle underneath.
        VBoxContainer left = Kit.Column(6);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.AddChild(_map);
        _log.CustomMinimumSize = new Vector2(0, 120);
        _log.SizeFlagsVertical = SizeFlags.Fill;
        _log.AddThemeFontSizeOverride("normal_font_size", 14);
        var logStyle = new StyleBoxFlat { BgColor = Kit.Panel };
        logStyle.SetCornerRadiusAll(6);
        logStyle.SetContentMarginAll(8);
        _log.AddThemeStyleboxOverride("normal", logStyle);
        left.AddChild(_log);
        middle.AddChild(left);
        middle.AddChild(BuildSidePanel());
        page.AddChild(middle);

        // ---- footer ----
        HBoxContainer footer = Kit.Row(16);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.VerticalAlignment = VerticalAlignment.Center;
        footer.AddChild(_status);
        footer.AddChild(Kit.Label($"{playerName} · {server.BaseUrl}", 14, Kit.Dim));
        footer.AddChild(Kit.Button("Sign out", () => SignOut?.Invoke()));
        page.AddChild(footer);

        SetTool(MapTool.Select);
        AcceptRealm(realm);
        _ = PollAsync(); // first map straight away
    }

    private PanelContainer BuildSidePanel()
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(400, 0) };
        var style = new StyleBoxFlat { BgColor = Kit.Panel };
        style.SetCornerRadiusAll(6);
        style.SetContentMarginAll(12);
        panel.AddThemeStyleboxOverride("panel", style);

        // The panel scrolls if the window is too short for everything in it.
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        VBoxContainer column = Kit.Column(8);
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(column);

        column.AddChild(Kit.Label("Tools  (keys 1–6, F to fit)", 14, Kit.Dim));
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        var group = new ButtonGroup();
        foreach ((MapTool tool, string text) in new[]
                 {
                     (MapTool.Select, "1 Select"), (MapTool.Farm, "2 Farm"), (MapTool.ClearFarm, "3 Unfarm"),
                     (MapTool.Wall, "4 Wall"), (MapTool.Bed, "5 Bed"), (MapTool.Remove, "6 Remove"),
                 })
        {
            var button = new Button { Text = text, ToggleMode = true, ButtonGroup = group, CustomMinimumSize = new Vector2(112, 34), FocusMode = FocusModeEnum.None };
            button.Pressed += () => SetTool(tool);
            _toolButtons[tool] = button;
            grid.AddChild(button);
        }
        column.AddChild(grid);
        _toolHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_toolHint);
        column.AddChild(new HSeparator());

        column.AddChild(Kit.Label("Believers", 14, Kit.Dim));
        column.AddChild(_pawnList);
        column.AddChild(new HSeparator());
        column.AddChild(_pawnPanel);
        return panel;
    }

    private void SetTool(MapTool tool)
    {
        _map.Tool = tool;
        _map.CancelDrag();
        _toolButtons[tool].ButtonPressed = true;
        _toolHint.Text = tool switch
        {
            MapTool.Select => "Click a believer to see their needs and set their work. Wheel to zoom, right-drag to pan.",
            MapTool.Farm => "Drag over open ground to mark farmland. Farmers sow it and harvest the crops.",
            MapTool.ClearFarm => "Drag to stop farming those tiles.",
            MapTool.Wall => $"Drag to plan walls ({ZoneRules.WoodFor(Structure.Wall)} wood each). Builders fetch the wood and raise them.",
            MapTool.Bed => $"Drag to plan beds ({ZoneRules.WoodFor(Structure.Bed)} wood each). Believers sleep better in beds.",
            _ => "Drag to cancel plans and tear down walls and beds (half the wood comes back).",
        };
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        MapTool? tool = key.Keycode switch
        {
            Key.Key1 => MapTool.Select, Key.Key2 => MapTool.Farm, Key.Key3 => MapTool.ClearFarm,
            Key.Key4 => MapTool.Wall, Key.Key5 => MapTool.Bed, Key.Key6 => MapTool.Remove,
            Key.Escape => MapTool.Select,
            _ => null,
        };
        if (tool is { } t) SetTool(t);
        else if (key.Keycode == Key.F) _map.FitAll();
        else return;
        GetViewport().SetInputAsHandled();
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
        try
        {
            Apply(await _server.GetZoneAsync(), request);
            if (_status.Text.StartsWith("Can't reach")) _status.Text = "";
        }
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
            if (message is not null) _status.Text = string.Format(message, result.Changed);
        }
        catch (ServerException e) { Fail(e); }
    }

    private void OnAreaChosen(MapTool tool, TileRect area)
    {
        _ = tool switch
        {
            MapTool.Farm => OrderAsync(() => _server.SetFarmAsync(area, true), "Marked {0} tiles as farmland.", "Nothing to mark there: farmland needs open soil, grass or sand."),
            MapTool.ClearFarm => OrderAsync(() => _server.SetFarmAsync(area, false), "Cleared {0} farm tiles.", "There was no farmland there."),
            MapTool.Wall => OrderAsync(() => _server.BuildAsync("wall", area), "Planned {0} wall tiles.", "Walls can't go there (water, trees, or something already built)."),
            MapTool.Bed => OrderAsync(() => _server.BuildAsync("bed", area), "Planned {0} beds.", "Beds can't go there (water, trees, or something already built)."),
            MapTool.Remove => OrderAsync(() => _server.RemoveAsync(area), "Removed {0} things.", "Nothing to remove there."),
            _ => Task.CompletedTask,
        };
    }

    /// <summary>Shows a server answer, unless a newer one is already on screen.</summary>
    private void Apply(ZoneSnapshot snapshot, long request)
    {
        if (request < _appliedRequest) return;
        _appliedRequest = request;
        AcceptRealm(snapshot.Realm);
        _zone = snapshot.Zone;
        _map.ShowZone(snapshot.Zone);

        _stores.Text = $"Food {snapshot.Zone.Food}   Wood {snapshot.Zone.Wood}";
        _raid.Text = snapshot.Zone.Raid ? "⚠ Wolves are attacking!" : "";
        UpdatePawnList(snapshot.Zone);
        UpdateLog(snapshot.Zone);
    }

    private void AcceptRealm(RealmSnapshot realm)
    {
        _realm = realm;
        _clockOffset = realm.ServerTimeUtc - DateTime.UtcNow; // ignores network delay; fine for a display
        _name.Text = realm.Name;
        _faith.Text = $"Faith {Kit.Number(realm.Faith)} (+{Kit.Number(realm.FaithPerDay)}/day)";
        _people.Text = $"Believers {realm.Believers}";
    }

    // ---------------------------------------------------------------- believers

    private void UpdatePawnList(ZoneView zone)
    {
        // Reuse buttons so a click isn't lost when the list refreshes.
        while (_pawnButtons.Count < zone.Pawns.Count)
        {
            var button = new Button { Alignment = HorizontalAlignment.Left, ClipText = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 26) };
            button.AddThemeFontSizeOverride("font_size", 15);
            int index = _pawnButtons.Count;
            button.Pressed += () => { if (_zone is { } z && index < z.Pawns.Count) Select(z.Pawns[index].Id, center: true); };
            _pawnButtons.Add(button);
            _pawnList.AddChild(button);
        }
        for (int i = 0; i < _pawnButtons.Count; i++)
        {
            Button button = _pawnButtons[i];
            button.Visible = i < zone.Pawns.Count;
            if (!button.Visible) continue;
            PawnView p = zone.Pawns[i];
            string hurt = p.Health < 1 ? $"  ♥{p.Health * 100:0}%" : "";
            button.Text = $"{(p.Id == _map.SelectedPawn ? "▶ " : "")}{p.Name}  ·  {p.Activity}{hurt}";
        }
        if (zone.Pawns.Count == 0) _status.Text = "No believers are left. Wanderers may still find the shrine.";

        PawnView? selected = zone.Pawns.FirstOrDefault(p => p.Id == _map.SelectedPawn);
        if (selected is null) _map.SelectedPawn = null;
        _pawnPanel.ShowPawn(selected);
    }

    private void Select(int? pawnId, bool center = false)
    {
        _map.SelectedPawn = pawnId;
        if (_zone is null) return;
        PawnView? pawn = _zone.Pawns.FirstOrDefault(p => p.Id == pawnId);
        if (center && pawn is not null) _map.CenterOn(pawn.X, pawn.Y);
        UpdatePawnList(_zone);
    }

    /// <summary>For the --select and --zoom test flags: selects the first believer, optionally zoomed in on them.</summary>
    public void TestSelectFirst(float zoom)
    {
        if (_zone is { Pawns.Count: > 0 } z)
        {
            if (zoom > 0) _map.SetZoom(zoom);
            Select(z.Pawns[0].Id, center: zoom > 0);
        }
        else GetTree().CreateTimer(0.5).Timeout += () => TestSelectFirst(zoom); // map not loaded yet: try again shortly
    }

    // ---------------------------------------------------------------- chronicle

    private void UpdateLog(ZoneView zone)
    {
        long lastTick = zone.Log.Count > 0 ? zone.Log[^1].Tick : -1;
        if (lastTick == _lastLogTick && zone.Log.Count == _lastLogCount) return;
        (_lastLogTick, _lastLogCount) = (lastTick, zone.Log.Count);

        var text = new System.Text.StringBuilder();
        foreach (LogEntry entry in zone.Log)
        {
            string colour = entry.Kind switch { LogKind.Good => "#7fc47f", LogKind.Bad => "#e07a6a", _ => "#e6e2d6" };
            RealmDate date = Calendar.DateAt(entry.Tick * ZoneRules.MsPerTick);
            int hour = (int)(entry.Tick % ZoneRules.TicksPerDay / ZoneRules.TicksPerHour);
            text.Append($"[color=#9a968c]{date.Season} {date.DayOfSeason}, {hour:00}:00[/color]  [color={colour}]{Escape(entry.Text)}[/color]\n");
        }
        _log.Text = text.ToString();
    }

    private static string Escape(string s) => s.Replace("[", "[lb]");

    // ---------------------------------------------------------------- clock and boost

    /// <summary>Works out where the realm clock is right now from the last snapshot.</summary>
    private void UpdateClock()
    {
        DateTime serverNow = DateTime.UtcNow + _clockOffset;
        if (serverNow < _realm.ServerTimeUtc) serverNow = _realm.ServerTimeUtc;
        long realmMs = _realm.RealmMs + RealmSim.RealmMsBetween(_realm.ServerTimeUtc, serverNow, _realm.BoostEndsUtc);
        RealmDate date = Calendar.DateAt(realmMs);
        bool boosted = _realm.BoostEndsUtc is { } end && serverNow < end;

        int hour = (int)(date.DayProgress * 24);
        _date.Text = $"Year {date.Year} · {date.Season} {date.DayOfSeason} · {hour:00}:{(int)(date.DayProgress * 24 * 60) % 60:00}";
        _dayBar.Value = date.DayProgress;

        if (boosted)
        {
            _speed.Text = $"10× · {Kit.Duration(_realm.BoostEndsUtc!.Value - serverNow)} left";
            _speed.AddThemeColorOverride("font_color", Kit.Boost);
        }
        else
        {
            _speed.Text = "Speed 1×";
            _speed.AddThemeColorOverride("font_color", Kit.Text);
        }
        int left = _realm.BoostsLeftToday;
        _boost.Text = boosted ? "Boost running" : left > 0 ? $"Boost 10× ({left} left)" : "No boosts left";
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
            _status.Text = "Boost started: time runs 10× faster for 2 hours.";
        }
        catch (ServerException e) { Fail(e); }
        finally { _boosting = false; }
    }

    /// <summary>For the --boost test flag.</summary>
    public void TestBoost() => _ = StartBoostAsync();

    private void Fail(ServerException e)
    {
        if (e.Status == System.Net.HttpStatusCode.Unauthorized) SignInExpired?.Invoke(e.Message);
        else _status.Text = e.Message; // e.g. the server is briefly down: keep showing the last state
    }
}
