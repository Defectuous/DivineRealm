using DivineRealm.Client.Net;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// The first screen: play online (sign in to a game server) or offline (a realm saved on
/// this computer). Online sign-in is Discord/Google through the browser, or a quick
/// "dev sign-in" by name when the server runs in development mode.
/// </summary>
public partial class StartScreen : CenterContainer
{
    /// <summary>The player picked offline play.</summary>
    public event Action? OfflineChosen;

    /// <summary>The player is signed in; the client carries their token.</summary>
    public event Action<ServerClient, PlayerInfo>? SignedIn;

    private readonly string _accountPath;
    private readonly LineEdit _url;
    private readonly Label _status;
    private readonly VBoxContainer _signIn; // filled once we know what the server offers
    private bool _busy;

    public StartScreen(string defaultUrl, string accountPath)
    {
        _accountPath = accountPath;
        SetAnchorsPreset(LayoutPreset.FullRect);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(560, 0) };
        column.AddThemeConstantOverride("separation", 14);
        column.AddChild(Kit.Label("DIVINE REALM", Kit.Gold, 40));
        column.AddChild(Kit.Label("Every god has a pocket world. Where does yours live?", Kit.Text, 16));

        // ---- Online
        var online = new VBoxContainer();
        online.AddThemeConstantOverride("separation", 10);
        online.AddChild(Kit.Label("Play online", Kit.Gold, 20));
        online.AddChild(Wrapped(Kit.Label("Your realm lives on the game server and keeps going while you're away. Needed for trading and raids later.", Kit.Dim, 13)));

        var urlRow = new HBoxContainer();
        urlRow.AddThemeConstantOverride("separation", 8);
        urlRow.AddChild(Kit.Label("Server", Kit.Text, 14));
        _url = new LineEdit { Text = defaultUrl, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _url.TextSubmitted += _ => Connect();
        urlRow.AddChild(_url);
        var connect = new Button { Text = "Connect" };
        connect.Pressed += Connect;
        urlRow.AddChild(connect);
        online.AddChild(urlRow);

        _status = Wrapped(Kit.Label("", Kit.Dim, 13));
        online.AddChild(_status);
        _signIn = new VBoxContainer();
        _signIn.AddThemeConstantOverride("separation", 8);
        online.AddChild(_signIn);
        column.AddChild(Kit.Card(online, 20));

        // ---- Offline
        var offline = new VBoxContainer();
        offline.AddThemeConstantOverride("separation", 10);
        offline.AddChild(Kit.Label("Play offline", Kit.Gold, 20));
        offline.AddChild(Wrapped(Kit.Label("A private realm saved on this computer, with the sandbox for skipping years. It can't trade or be raided.", Kit.Dim, 13)));
        var playOffline = new Button { Text = "Play offline" };
        playOffline.Pressed += () => { if (!_busy) OfflineChosen?.Invoke(); };
        offline.AddChild(playOffline);
        column.AddChild(Kit.Card(offline, 20));

        AddChild(column);
    }

    public override void _Ready()
    {
        // Signed in before? Use that server and offer "Continue".
        if (AccountStore.Load(_accountPath) is { } saved) _url.Text = saved.ServerUrl;
        Connect();
    }

    private string ServerUrl => _url.Text.Trim().TrimEnd('/');

    /// <summary>Asks the server which sign-in methods it offers and shows a button for each.</summary>
    // `async void` is only for event handlers (like here): nothing awaits them, so they
    // must catch their own errors. Everywhere else async methods return Task.
    private async void Connect() => await ConnectAsync(null);

    /// <summary><paramref name="note"/>: shown instead of "Connected" (e.g. why we're back here).</summary>
    private async Task ConnectAsync(string? note)
    {
        if (_busy) return;
        _busy = true;
        ClearSignIn();
        string url = ServerUrl;
        SetStatus($"Connecting to {url}...", Kit.Dim);
        try
        {
            using var probe = new ServerClient(url);
            SignInOptions options = await probe.GetSignInOptionsAsync();
            if (note is null) SetStatus("Connected. Sign in to play:", Kit.Good); else SetStatus(note, Kit.Bad);

            if (AccountStore.Load(_accountPath) is { } saved && saved.ServerUrl == url)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 8);
                var resume = new Button { Text = $"Continue as {saved.DisplayName}", SizeFlagsHorizontal = SizeFlags.ExpandFill };
                resume.Pressed += () => Run(() => Finish(new ServerClient(url), saved.Token));
                var signOut = new Button { Text = "Sign out" };
                signOut.Pressed += () => { AccountStore.Clear(_accountPath); Connect(); };
                row.AddChild(resume);
                row.AddChild(signOut);
                _signIn.AddChild(row);
            }

            foreach (string provider in options.Providers)
            {
                var button = new Button { Text = $"Sign in with {Capitalize(provider)}" };
                button.Pressed += () => Run(() => BrowserSignIn(url, provider));
                _signIn.AddChild(button);
            }

            if (options.DevLogin)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 8);
                var name = new LineEdit { PlaceholderText = "Any name (development server)", SizeFlagsHorizontal = SizeFlags.ExpandFill, MaxLength = 40 };
                var dev = new Button { Text = "Dev sign-in" };
                dev.Pressed += () => Run(() => DevSignIn(url, name.Text));
                name.TextSubmitted += _ => Run(() => DevSignIn(url, name.Text));
                row.AddChild(name);
                row.AddChild(dev);
                _signIn.AddChild(row);
            }

            if (options.Providers.Count == 0 && !options.DevLogin)
                SetStatus("This server has no sign-in methods set up yet (see the README: Discord/Google keys).", Kit.Bad);
        }
        catch (ServerException ex)
        {
            SetStatus(ex.Message, Kit.Bad);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Runs one sign-in attempt, showing any error instead of crashing.</summary>
    // C# vs Python: Func<Task> is "a function returning an awaitable", like Callable[[], Awaitable[None]].
    private async void Run(Func<Task> attempt)
    {
        if (_busy) return;
        _busy = true;
        string? expired = null;
        try
        {
            await attempt();
        }
        catch (ServerException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized)
        {
            expired = ex.Message; // the saved token no longer works: forget it, redraw the buttons
            AccountStore.Clear(_accountPath);
        }
        catch (ServerException ex)
        {
            SetStatus(ex.Message, Kit.Bad);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Sign-in timed out. Try again.", Kit.Bad);
        }
        finally
        {
            _busy = false;
        }
        if (expired is not null) await ConnectAsync(expired);
    }

    private async Task DevSignIn(string url, string name)
    {
        name = name.Trim();
        if (name.Length == 0) { SetStatus("Type a name first.", Kit.Bad); return; }
        var client = new ServerClient(url);
        await Finish(client, await client.DevLoginAsync(name));
    }

    /// <summary>
    /// Discord/Google: the browser does the sign-in, then sends the token back to a
    /// tiny listener on this computer (see LoopbackSignIn).
    /// </summary>
    private async Task BrowserSignIn(string url, string provider)
    {
        var client = new ServerClient(url);
        using var loopback = new LoopbackSignIn();
        OS.ShellOpen(client.LoginUrl(provider, loopback.ReturnUrl));
        SetStatus($"Finish signing in with {Capitalize(provider)} in your browser...", Kit.Gold);
        string token = await loopback.WaitForTokenAsync(TimeSpan.FromMinutes(5));
        await Finish(client, token);
    }

    /// <summary>Checks the token works, remembers it, and hands over to the game.</summary>
    private async Task Finish(ServerClient client, string token)
    {
        client.SetToken(token);
        SetStatus("Signing in...", Kit.Dim);
        PlayerInfo me = await client.GetMeAsync(); // 401 here = expired token, handled in Run
        AccountStore.Save(_accountPath, new SavedAccount(client.BaseUrl, token, me.DisplayName));
        SignedIn?.Invoke(client, me);
    }

    private void ClearSignIn()
    {
        foreach (Node child in _signIn.GetChildren()) child.QueueFree();
    }

    private void SetStatus(string text, Color color)
    {
        _status.Text = text;
        _status.AddThemeColorOverride("font_color", color);
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static Label Wrapped(Label label)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }
}
