using Godot;
using Realmforge.Client.Net;

namespace Realmforge.Client.Ui;

/// <summary>Shown to a signed-in player who has no realm yet: name it and it's born.</summary>
public partial class CreateRealmScreen : Control
{
    public event Action<RealmSnapshot>? Created;
    public event Action? SignOut;

    private readonly ServerClient _server;
    private readonly LineEdit _name = Kit.Input("Name your realm");
    private readonly Label _status = Kit.Label("", 16, Kit.Bad);
    private bool _busy;

    public CreateRealmScreen(ServerClient server, string playerName)
    {
        _server = server;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _name.MaxLength = 40;
        _name.TextSubmitted += submitted => _ = CreateAsync();

        VBoxContainer column = Kit.Column();
        column.AddChild(Kit.Label($"Welcome, {playerName}", 30, Kit.Gold));
        var intro = Kit.Label("You are a young god of rank G. Somewhere beyond the world, a pocket realm waits for you, with eight believers in it. Name it, and its clock starts: one real day is one realm year.", 16, Kit.Dim);
        intro.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(intro);
        column.AddChild(_name);
        column.AddChild(Kit.Button("Create realm", () => _ = CreateAsync()));
        column.AddChild(_status);
        column.AddChild(Kit.Button("Sign out", () => SignOut?.Invoke()));
        AddChild(Kit.Centered(column, 520));
    }

    public override void _Ready() => _name.GrabFocus();

    private async Task CreateAsync()
    {
        if (_busy) return;
        _busy = true;
        _status.Text = "";
        try
        {
            Created?.Invoke(await _server.CreateRealmAsync(_name.Text));
        }
        catch (ServerException e)
        {
            _status.Text = e.Message;
        }
        finally
        {
            _busy = false;
        }
    }
}
