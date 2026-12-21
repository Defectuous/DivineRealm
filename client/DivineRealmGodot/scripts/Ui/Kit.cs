using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>
/// Colours and small factory helpers, so every panel looks the same.
/// The UI is built in code (not in the Godot editor) so it can be read and reviewed
/// like the rest of the project.
/// </summary>
public static class Kit
{
    // ---- Palette ----
    public static readonly Color Background = new("#14161c");
    public static readonly Color Panel = new("#1d2029");
    public static readonly Color PanelBorder = new("#2c3040");
    public static readonly Color Text = new("#e6e2d6");
    public static readonly Color Dim = new("#8c8a84");
    public static readonly Color Gold = new("#e8c15a");
    public static readonly Color Faith = new("#9fc7ff");
    public static readonly Color Good = new("#8fd18a");
    public static readonly Color Bad = new("#ff8a7a");
    public static readonly Color Blessing = new("#d79bff");

    // C# vs Python: `new Label { Text = text }` creates the object and sets properties in
    // one expression ("object initializer"), like Label(text=text) with keyword arguments.

    public static Label Label(string text = "", Color? color = null, int size = 16)
    {
        var label = new Label { Text = text };
        label.AddThemeColorOverride("font_color", color ?? Text);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    /// <summary>A rounded dark panel with padding, holding <paramref name="content"/>.</summary>
    public static PanelContainer Card(Control content, int padding = 12)
    {
        var style = new StyleBoxFlat
        {
            BgColor = Panel,
            BorderColor = PanelBorder,
            ContentMarginLeft = padding,
            ContentMarginRight = padding,
            ContentMarginTop = padding,
            ContentMarginBottom = padding,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);

        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", style);
        panel.AddChild(content);
        return panel;
    }

    /// <summary>A small caption over a big value, used in the top bar.</summary>
    public static (VBoxContainer Box, Label Value) Stat(string caption, Color valueColor)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 0);
        box.AddChild(Label(caption.ToUpperInvariant(), Dim, 11));
        Label value = Label("", valueColor, 20);
        box.AddChild(value);
        return (box, value);
    }

    public static Color BiomeColor(Sim.Models.Biome biome) => biome switch
    {
        Sim.Models.Biome.Grassland => new Color("#7fa35a"),
        Sim.Models.Biome.Forest => new Color("#3f7a4a"),
        Sim.Models.Biome.Mountain => new Color("#8a8580"),
        Sim.Models.Biome.Desert => new Color("#d2b26a"),
        Sim.Models.Biome.Tundra => new Color("#b9c8cf"),
        Sim.Models.Biome.Wetland => new Color("#4f8a80"),
        Sim.Models.Biome.Coast => new Color("#4f86b8"),
        _ => Colors.Gray,
    };
}
