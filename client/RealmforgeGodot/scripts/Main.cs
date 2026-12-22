using Godot;
using Realmforge.Client.Net;
using Realmforge.Client.Ui;

namespace Realmforge.Client;

/// <summary>
/// Root of the game window. Decides which screen to show: sign-in, create a realm, or the
/// realm itself. Remembers the sign-in in the user folder so the next start goes straight in.
///
/// Optional command-line arguments, given after "--" (handy for testing):
///   --server URL       server to use (otherwise the saved one, or the home server)
///   --dev-login NAME   sign in with the test sign-in as NAME
///   --new NAME         create a realm with this name if the player has none
///   --boost            start an ad boost once the realm is open
///   --select           select the first believer once the map has loaded
///   --zoom N           also zoom in to N (a tile is 16 × N pixels) and centre on them
///   --open WHAT        open a window or menu: work, chronicle, Zones, Build, Orders
///   --screenshot PATH  save a PNG of the window after a few seconds, then quit
///   --delay SECONDS    with --screenshot: how long to wait first (default 3)
/// </summary>
public partial class Main : Control
{
    private const string HomeServer = "http://192.168.1.151:5248";

    private readonly Dictionary<string, string> _args = new();
    private ServerClient? _server;
    private Control? _screen;

    private static string AccountPath => ProjectSettings.GlobalizePath("user://account.json");

    // _Ready runs once when the node enters the scene, like __init__ for the scene tree.
    public override void _Ready()
    {
        ParseArgs();
        Theme = Kit.MakeTheme(); // applies to every control in the window
        var background = new ColorRect { Color = Kit.Background };
        background.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(background);

        if (_args.TryGetValue("screenshot", out string? shot))
            _ = ScreenshotAndQuitAsync(shot, double.Parse(_args.GetValueOrDefault("delay") ?? "3", System.Globalization.CultureInfo.InvariantCulture));

        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        SavedAccount? saved = AccountStore.Load(AccountPath);
        string serverUrl = _args.GetValueOrDefault("server") ?? saved?.ServerUrl ?? HomeServer;

        if (_args.TryGetValue("dev-login", out string? devName))
        {
            try
            {
                using var anonymous = new ServerClient(serverUrl);
                await OpenAsync(anonymous.BaseUrl, await anonymous.DevLoginAsync(devName));
            }
            catch (ServerException e) { ShowSignIn(serverUrl, e.Message); }
        }
        else if (saved is not null && saved.ServerUrl == serverUrl.TrimEnd('/'))
        {
            await OpenAsync(saved.ServerUrl, saved.Token);
        }
        else
        {
            ShowSignIn(serverUrl);
        }
    }

    private void ShowSignIn(string serverUrl, string? message = null)
    {
        var screen = new SignInScreen(serverUrl, message);
        screen.SignedIn += (url, token) => _ = OpenAsync(url, token);
        Show(screen);
    }

    /// <summary>Signed in: check the token, remember it, and show the realm (or create one).</summary>
    private async Task OpenAsync(string serverUrl, string token)
    {
        _server?.Dispose();
        _server = new ServerClient(serverUrl, token);
        try
        {
            PlayerInfo me = await _server.GetMeAsync();
            AccountStore.Save(AccountPath, new SavedAccount(_server.BaseUrl, token, me.DisplayName));

            if (me.HasRealm) ShowRealm(await _server.GetRealmAsync(), me.DisplayName);
            else if (_args.TryGetValue("new", out string? name)) ShowRealm(await _server.CreateRealmAsync(name), me.DisplayName);
            else ShowCreateRealm(me.DisplayName);
        }
        catch (ServerException e)
        {
            if (e.Status == System.Net.HttpStatusCode.Unauthorized) AccountStore.Clear(AccountPath);
            ShowSignIn(serverUrl, e.Message);
        }
    }

    private void ShowCreateRealm(string playerName)
    {
        var screen = new CreateRealmScreen(_server!, playerName);
        screen.Created += realm => ShowRealm(realm, playerName);
        screen.SignOut += SignOut;
        Show(screen);
    }

    private void ShowRealm(RealmSnapshot realm, string playerName)
    {
        var screen = new RealmScreen(_server!, realm, playerName);
        screen.SignOut += SignOut;
        screen.SignInExpired += message =>
        {
            AccountStore.Clear(AccountPath);
            ShowSignIn(_server!.BaseUrl, message);
        };
        Show(screen);
        if (_args.Remove("boost")) Callable.From(screen.TestBoost).CallDeferred();
        float zoom = _args.Remove("zoom", out string? z) ? float.Parse(z, System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (_args.Remove("select") || zoom > 0) Callable.From(() => screen.TestSelectFirst(zoom)).CallDeferred();
        if (_args.Remove("open", out string? open)) GetTree().CreateTimer(2).Timeout += () => screen.TestOpen(open);
    }

    private void SignOut()
    {
        string url = _server?.BaseUrl ?? HomeServer;
        AccountStore.Clear(AccountPath);
        ShowSignIn(url);
    }

    /// <summary>Replaces the current screen.</summary>
    private void Show(Control screen)
    {
        _screen?.QueueFree();
        _screen = screen;
        AddChild(screen);
    }

    private void ParseArgs()
    {
        string[] args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            bool hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--");
            _args[args[i][2..]] = hasValue ? args[++i] : "";
        }
    }

    private async Task ScreenshotAndQuitAsync(string path, double delaySeconds)
    {
        await ToSignal(GetTree().CreateTimer(delaySeconds), SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng(path);
        GetTree().Quit();
    }
}
