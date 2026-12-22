using Godot;
using Realmforge.Client.Net;
using Realmforge.Sim;
using Realmforge.Sim.Time;

namespace Realmforge.Client.Ui;

/// <summary>
/// The realm: its date, a running clock, faith and believers, and the boost button.
///
/// The server is the only one that really advances the realm. Between updates this screen
/// moves the clock forward itself with the same time math (RealmSim.RealmMsBetween), so
/// the day bar glides instead of jumping; every 15 seconds it asks the server again and
/// takes its numbers as the truth.
/// </summary>
public partial class RealmScreen : Control
{
    private const double RefreshSeconds = 15;

    public event Action? SignOut;
    public event Action<string>? SignInExpired;

    private readonly ServerClient _server;
    private RealmSnapshot _realm;
    private TimeSpan _clockOffset;       // server clock minus this computer's clock
    private double _sinceRefresh;
    private bool _busy;

    private readonly Label _name = Kit.Label("", 34, Kit.Gold);
    private readonly Label _subtitle = Kit.Label("", 16, Kit.Dim);
    private readonly Label _date = Kit.Label("", 28);
    private readonly ProgressBar _dayBar = Kit.Bar();
    private readonly Label _dayText = Kit.Label("", 14, Kit.Dim);
    private readonly ProgressBar _yearBar = Kit.Bar(Kit.Good);
    private readonly Label _yearText = Kit.Label("", 14, Kit.Dim);
    private readonly Label _faith = Kit.Label("", 26, Kit.Gold);
    private readonly Label _faithRate = Kit.Label("", 14, Kit.Dim);
    private readonly Label _believers = Kit.Label("", 26);
    private readonly Label _rank = Kit.Label("", 26);
    private readonly Label _speed = Kit.Label("", 20);
    private readonly Button _boost;
    private readonly Label _status = Kit.Label("", 14, Kit.Dim);

    public RealmScreen(ServerClient server, RealmSnapshot realm, string playerName)
    {
        _server = server;
        _realm = realm;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _boost = Kit.Button("", () => _ = StartBoostAsync());

        VBoxContainer column = Kit.Column(14);
        column.AddChild(_name);
        column.AddChild(_subtitle);
        column.AddChild(new HSeparator());
        column.AddChild(_date);
        column.AddChild(_dayBar);
        column.AddChild(_dayText);
        column.AddChild(_yearBar);
        column.AddChild(_yearText);
        column.AddChild(new HSeparator());

        HBoxContainer stats = Kit.Row(48);
        stats.AddChild(Stat("Faith", _faith, _faithRate));
        stats.AddChild(Stat("Believers", _believers, Kit.Label("in the realm", 14, Kit.Dim)));
        stats.AddChild(Stat("Divinity rank", _rank, Kit.Label("from G to SSS+", 14, Kit.Dim)));
        column.AddChild(stats);
        column.AddChild(new HSeparator());

        HBoxContainer speedRow = Kit.Row(16);
        _speed.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _speed.VerticalAlignment = VerticalAlignment.Center;
        speedRow.AddChild(_speed);
        speedRow.AddChild(_boost);
        column.AddChild(speedRow);

        HBoxContainer footer = Kit.Row(16);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.VerticalAlignment = VerticalAlignment.Center;
        footer.AddChild(_status);
        footer.AddChild(Kit.Label($"{playerName} · {server.BaseUrl}", 14, Kit.Dim));
        footer.AddChild(Kit.Button("Sign out", () => SignOut?.Invoke()));
        column.AddChild(footer);

        AddChild(Kit.Centered(column, 820));
        Accept(realm);
    }

    private static VBoxContainer Stat(string title, Label value, Label detail)
    {
        VBoxContainer box = Kit.Column(2);
        box.AddChild(Kit.Label(title, 14, Kit.Dim));
        box.AddChild(value);
        box.AddChild(detail);
        return box;
    }

    /// <summary>Takes a fresh answer from the server as the new truth.</summary>
    private void Accept(RealmSnapshot realm)
    {
        _realm = realm;
        _clockOffset = realm.ServerTimeUtc - DateTime.UtcNow; // ignores network delay; fine for a display
        _sinceRefresh = 0;
        _name.Text = realm.Name;
        _subtitle.Text = $"Born {realm.CreatedUtc.ToLocalTime():d MMM yyyy, HH:mm} · 1 real day = 1 realm year";
        UpdateDisplay();
    }

    // _Process runs every frame (delta = seconds since the last frame), like a game loop body.
    public override void _Process(double delta)
    {
        UpdateDisplay();
        _sinceRefresh += delta;
        if (_sinceRefresh >= RefreshSeconds) _ = RefreshAsync();
    }

    /// <summary>Works out where the realm is right now from the last snapshot and shows it.</summary>
    private void UpdateDisplay()
    {
        DateTime serverNow = DateTime.UtcNow + _clockOffset;
        if (serverNow < _realm.ServerTimeUtc) serverNow = _realm.ServerTimeUtc;
        long realmMs = _realm.RealmMs + RealmSim.RealmMsBetween(_realm.ServerTimeUtc, serverNow, _realm.BoostEndsUtc);
        RealmDate date = Calendar.DateAt(realmMs);
        bool boosted = _realm.BoostEndsUtc is { } end && serverNow < end;
        int speed = boosted ? Boosts.Multiplier : 1;

        _date.Text = $"Year {date.Year}  ·  {date.Season}  ·  Day {date.DayOfSeason} of {Calendar.DaysPerSeason}";
        _dayBar.Value = date.DayProgress;
        double realMsLeftToday = (1 - date.DayProgress) * Calendar.MsPerDay / (Calendar.RealmMsPerRealMs * speed);
        _dayText.Text = $"Next day in {Kit.Duration(TimeSpan.FromMilliseconds(realMsLeftToday))}";

        long dayOfYear = Calendar.DayNumber(realmMs) % Calendar.DaysPerYear;
        _yearBar.Value = (dayOfYear + date.DayProgress) / Calendar.DaysPerYear;
        _yearText.Text = $"Day {dayOfYear + 1} of {Calendar.DaysPerYear} this year";

        // Faith arrives at the end of each day; count the days that ended since the snapshot.
        long daysEnded = Calendar.DayNumber(realmMs) - Calendar.DayNumber(_realm.RealmMs);
        _faith.Text = Kit.Number(_realm.Faith + daysEnded * _realm.FaithPerDay);
        _faithRate.Text = $"+{Kit.Number(_realm.FaithPerDay)} per realm day";
        _believers.Text = Kit.Number(_realm.Believers);
        _rank.Text = _realm.Rank;

        if (boosted)
        {
            _speed.Text = $"Speed 10×  ·  boost ends in {Kit.Duration(_realm.BoostEndsUtc!.Value - serverNow)}";
            _speed.AddThemeColorOverride("font_color", Kit.Boost);
        }
        else
        {
            _speed.Text = "Speed 1×";
            _speed.AddThemeColorOverride("font_color", Kit.Text);
        }
        int left = _realm.BoostsLeftToday;
        _boost.Text = left > 0 ? $"Boost: 10× for 2 hours ({left} left today)" : "No boosts left today";
        _boost.Disabled = left <= 0 || _busy;
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        _sinceRefresh = 0;
        try
        {
            Accept(await _server.GetRealmAsync());
            _status.Text = "";
        }
        catch (ServerException e) { Fail(e); }
        finally { _busy = false; }
    }

    /// <summary>
    /// An ad boost. There are no real ads yet, so the button grants it straight away; the ad
    /// network comes in a later step.
    /// </summary>
    private async Task StartBoostAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            Accept(await _server.StartBoostAsync());
            _status.Text = "Boost started: time runs 10× faster for 2 hours.";
        }
        catch (ServerException e) { Fail(e); }
        finally { _busy = false; }
    }

    /// <summary>For the --boost test flag.</summary>
    public void TestBoost() => _ = StartBoostAsync();

    private void Fail(ServerException e)
    {
        if (e.Status == System.Net.HttpStatusCode.Unauthorized) SignInExpired?.Invoke(e.Message);
        else _status.Text = e.Message; // e.g. the server is briefly down: keep showing the last state
    }
}
