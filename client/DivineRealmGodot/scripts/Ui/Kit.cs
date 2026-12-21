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

    /// <summary>
    /// The game-wide theme: clearly visible buttons (Godot's defaults blend into our dark
    /// panels). Set on the root node, it applies to every control below it.
    /// </summary>
    public static Theme CreateTheme()
    {
        var theme = new Theme();
        foreach (string type in new[] { "Button", "OptionButton" })
        {
            theme.SetStylebox("normal", type, ButtonBox(new Color("#2b3040"), new Color("#3b4257")));
            theme.SetStylebox("hover", type, ButtonBox(new Color("#363d51"), new Color("#56607c")));
            theme.SetStylebox("pressed", type, ButtonBox(new Color("#4a3f1f"), Gold));        // also "toggled on"
            theme.SetStylebox("hover_pressed", type, ButtonBox(new Color("#574a24"), Gold));
            theme.SetStylebox("disabled", type, ButtonBox(new Color("#1f222b"), new Color("#262a35")));
            theme.SetStylebox("focus", type, new StyleBoxEmpty());
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_hover_color", type, Colors.White);
            theme.SetColor("font_pressed_color", type, Gold);
            theme.SetColor("font_hover_pressed_color", type, Gold);
            theme.SetColor("font_disabled_color", type, new Color(Dim, 0.6f));
        }
        return theme;
    }

    private static StyleBoxFlat ButtonBox(Color background, Color border)
    {
        var box = new StyleBoxFlat
        {
            BgColor = background,
            BorderColor = border,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(4);
        return box;
    }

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
        Sim.Models.Biome.Coast => new Color("#a7b98a"), // sandy shore green (blue would look like sea on the map)
        _ => Colors.Gray,
    };

    public static Color SeasonColor(Sim.Models.Season season) => season switch
    {
        Sim.Models.Season.Spring => new Color("#8fd18a"),
        Sim.Models.Season.Summer => new Color("#e8c25a"),
        Sim.Models.Season.Autumn => new Color("#e08a3c"),
        _ => new Color("#a9d4ec"), // winter
    };

    /// <summary>What a season means for believers, short (for the map badge) and as a sentence.</summary>
    public static (string Short, string Sentence) SeasonText(Sim.Models.Season season) => season switch
    {
        Sim.Models.Season.Spring => ("animals breed, plants regrow", "Spring has come: animals breed and plants regrow."),
        Sim.Models.Season.Summer => ("fields growing", "Summer has come: the fields are growing."),
        Sim.Models.Season.Autumn => ("harvest time: the most food of the year", "Autumn has come: harvest time, the most food of the year."),
        _ => ("fields frozen: believers live on stored food", "Winter has come: the fields are frozen, and believers live on stored food."),
    };
}