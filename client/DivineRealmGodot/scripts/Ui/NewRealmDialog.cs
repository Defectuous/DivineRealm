using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>Shown when there's no saved realm: asks the new god to name their world.</summary>
public partial class NewRealmDialog : CenterContainer
{
    /// <summary>Called with the chosen name when the player confirms.</summary>
    public event Action<string>? Confirmed;

    private readonly LineEdit _name;

    public NewRealmDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(460, 0) };
        column.AddThemeConstantOverride("separation", 14);
        column.AddChild(Kit.Label("DIVINE REALM", Kit.Gold, 36));
        column.AddChild(Kit.Label("You are a new god. A pocket world awaits your name.", Kit.Text, 16));

        _name = new LineEdit { PlaceholderText = "Name your realm", MaxLength = 40 };
        _name.AddThemeFontSizeOverride("font_size", 20);
        _name.TextSubmitted += _ => Confirm(); // pressing Enter also confirms
        column.AddChild(_name);

        var create = new Button { Text = "Create realm" };
        create.AddThemeFontSizeOverride("font_size", 18);
        create.Pressed += Confirm;
        column.AddChild(create);

        column.AddChild(Kit.Label("Time flows in real time: one season per real hour, six realm years per real day, even while the game is closed.", Kit.Dim, 13));
        foreach (Node child in column.GetChildren())
            if (child is Label label) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        AddChild(Kit.Card(column, 28));
    }

    public override void _Ready() => _name.GrabFocus();

    private void Confirm()
    {
        string name = _name.Text.Trim();
        Confirmed?.Invoke(name.Length == 0 ? "Nameless" : name);
    }
}
