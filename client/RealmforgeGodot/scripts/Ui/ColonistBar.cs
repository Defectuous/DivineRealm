using Godot;
using Realmforge.Client.Map;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Ui;

/// <summary>
/// The row of believer portraits along the top of the screen, as in RimWorld. Click one to
/// select that believer; double-click to also jump the camera to them. Hurt believers get a
/// red name, sleeping ones are dimmed.
/// </summary>
public partial class ColonistBar : HBoxContainer
{
    public event Action<int, bool>? Chosen; // (pawn id, jump camera)

    private readonly List<Button> _buttons = new();
    private List<PawnView> _pawns = new();

    public ColonistBar() => AddThemeConstantOverride("separation", 4);

    public void ShowPawns(IReadOnlyList<PawnView> pawns, int? selected)
    {
        _pawns = pawns.ToList();
        while (_buttons.Count < pawns.Count) _buttons.Add(MakeButton(_buttons.Count));
        for (int i = 0; i < _buttons.Count; i++)
        {
            Button b = _buttons[i];
            b.Visible = i < pawns.Count;
            if (!b.Visible) continue;
            PawnView p = pawns[i];
            ((AtlasTexture)b.Icon).Region = Tiles.PersonFor(p.Id);
            b.Text = p.Name;
            b.TooltipText = $"{p.Name}, {p.Age}: {p.Activity}";
            b.AddThemeColorOverride("font_color", p.Health < 0.5 ? Kit.Bad : p.Health < 1 ? Kit.Gold : Kit.Text);
            b.Modulate = p.Activity == "Sleeping" ? new Color(0.7f, 0.7f, 0.8f) : Colors.White;
            b.ButtonPressed = p.Id == selected;
        }
    }

    private Button MakeButton(int index)
    {
        var button = new Button
        {
            Icon = Tiles.Icon(Tiles.CharacterPath, Tiles.People[0]),
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Center,
            VerticalIconAlignment = VerticalAlignment.Top,
            ToggleMode = true,
            FocusMode = FocusModeEnum.None,
            TextureFilter = TextureFilterEnum.Nearest,
            CustomMinimumSize = new Vector2(62, 70),
            ClipText = true,
        };
        button.AddThemeFontSizeOverride("font_size", 12);
        button.AddThemeStyleboxOverride("normal", Kit.Glass(4, 4, 0.75f));
        StyleBoxFlat picked = Kit.Glass(4, 4, 0.9f);
        picked.BorderColor = Kit.Gold;
        picked.SetBorderWidthAll(2);
        button.AddThemeStyleboxOverride("pressed", picked);
        button.AddThemeStyleboxOverride("hover_pressed", picked);
        button.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click && index < _pawns.Count)
            {
                Chosen?.Invoke(_pawns[index].Id, click.DoubleClick);
                button.AcceptEvent();
            }
        };
        AddChild(button);
        return button;
    }
}
