using Godot;
using Realmforge.Client.Net;

namespace Realmforge.Client.Ui;

/// <summary>
/// The first screen: which server, and how to sign in. Discord/Google buttons appear when
/// the server has them set up; the name-only dev sign-in appears where the server allows it
/// (home network only, never on the public address).
/// </summary>
public partial class SignInScreen : Control
{
    // C# vs Python: `partial` lets Godot's code generator add its own part of this class in
    // another file. Every Godot script class that extends a node must be partial.

    /// <summary>Signed in: the server URL and the game token.</summary>
    public event Action<string, string>? SignedIn;

    private readonly LineEdit _server;
    private readonly VBoxContainer _methods = Kit.Column(8);
    private readonly Label _status = Kit.Label("", 16, Kit.Dim);
    private LineEdit? _devName;
    private bool _busy;

    public SignInScreen(string serverUrl, string? message = null)
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        _server = Kit.Input("Server address", serverUrl);
        _server.TextSubmitted += submitted => _ = LoadMethodsAsync();

        VBoxContainer column = Kit.Column();
        column.AddChild(Kit.Label("REALMFORGE", 40, Kit.Gold));
        column.AddChild(Kit.Label("Sign in to your realm", 18, Kit.Dim));
        column.AddChild(new HSeparator());
        column.AddChild(Kit.Label("Server", 14, Kit.Dim));
        HBoxContainer serverRow = Kit.Row(8);
        _server.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        serverRow.AddChild(_server);
        serverRow.AddChild(Kit.Button("Connect", () => _ = LoadMethodsAsync()));
        column.AddChild(serverRow);
        column.AddChild(_methods);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_status);
        AddChild(Kit.Centered(column, 520));

        if (message is not null) ShowStatus(message, Kit.Bad);
    }

    public override void _Ready() => _ = LoadMethodsAsync();

    /// <summary>Asks the server which sign-in methods it offers and shows a button for each.</summary>
    private async Task LoadMethodsAsync()
    {
        if (_busy) return;
        _busy = true;
        foreach (Node child in _methods.GetChildren()) child.QueueFree();
        ShowStatus("Connecting...", Kit.Dim);
        try
        {
            using var server = new ServerClient(_server.Text);
            SignInOptions options = await server.GetSignInOptionsAsync();

            foreach (string provider in options.Providers)
            {
                string name = char.ToUpperInvariant(provider[0]) + provider[1..];
                _methods.AddChild(Kit.Button($"Sign in with {name}", () => _ = ProviderSignInAsync(provider)));
            }
            if (options.DevLogin)
            {
                _methods.AddChild(Kit.Label("Test sign-in (home network only): any name", 14, Kit.Dim));
                HBoxContainer row = Kit.Row(8);
                _devName = Kit.Input("Your god's name");
                _devName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                _devName.TextSubmitted += submitted => _ = DevSignInAsync();
                row.AddChild(_devName);
                row.AddChild(Kit.Button("Sign in", () => _ = DevSignInAsync()));
                _methods.AddChild(row);
            }
            ShowStatus(options.Providers.Count == 0 && !options.DevLogin
                ? "This server has no sign-in method set up yet."
                : "", Kit.Dim);
        }
        catch (ServerException e)
        {
            ShowStatus(e.Message, Kit.Bad);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task DevSignInAsync()
    {
        if (_busy || _devName is null) return;
        _busy = true;
        ShowStatus("Signing in...", Kit.Dim);
        try
        {
            using var server = new ServerClient(_server.Text);
            string token = await server.DevLoginAsync(_devName.Text);
            SignedIn?.Invoke(server.BaseUrl, token);
        }
        catch (ServerException e)
        {
            ShowStatus(e.Message, Kit.Bad);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Discord/Google: open the browser, then wait for it to hand the token back.</summary>
    private async Task ProviderSignInAsync(string provider)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            using var server = new ServerClient(_server.Text);
            using var loopback = new LoopbackSignIn();
            OS.ShellOpen(server.LoginUrl(provider, loopback.ReturnUrl));
            ShowStatus("Finish signing in in your browser...", Kit.Dim);
            string token = await loopback.WaitForTokenAsync(TimeSpan.FromMinutes(5));
            SignedIn?.Invoke(server.BaseUrl, token);
        }
        catch (OperationCanceledException)
        {
            ShowStatus("Sign-in timed out. Try again.", Kit.Bad);
        }
        catch (ServerException e)
        {
            ShowStatus(e.Message, Kit.Bad);
        }
        finally
        {
            _busy = false;
        }
    }

    private void ShowStatus(string text, Color color)
    {
        _status.Text = text;
        _status.AddThemeColorOverride("font_color", color);
    }
}
