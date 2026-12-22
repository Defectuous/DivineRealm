using Godot;

namespace Realmforge.Client.Ui;

/// <summary>
/// Small helpers for building the interface in code: colours, a theme, and one-line
/// constructors for common controls. Keeps the screens short and consistent.
/// </summary>
public static class Kit
{
    public static readonly Color Background = new("14161c");
    public static readonly Color Panel = new("1e212b");
    public static readonly Color Text = new("e6e2d6");
    public static readonly Color Dim = new("9a968c");
    public static readonly Color Gold = new("e3b65b");
    public static readonly Color Good = new("7fc47f");
    public static readonly Color Bad = new("e07a6a");
    public static readonly Color Boost = new("6fb6ff");

    /// <summary>The game's look: font sizes and panel styles, applied to the whole window.</summary>
    public static Theme MakeTheme()
    {
        var theme = new Theme { DefaultFontSize = 18 };
        theme.SetColor("font_color", "Label", Text);

        var panel = new StyleBoxFlat { BgColor = Panel };
        panel.SetCornerRadiusAll(8);
        panel.SetContentMarginAll(20);
        theme.SetStylebox("panel", "PanelContainer", panel);

        var barBack = new StyleBoxFlat { BgColor = new Color("2a2e3a") };
        barBack.SetCornerRadiusAll(4);
        var barFill = new StyleBoxFlat { BgColor = Gold };
        barFill.SetCornerRadiusAll(4);
        theme.SetStylebox("background", "ProgressBar", barBack);
        theme.SetStylebox("fill", "ProgressBar", barFill);
        return theme;
    }

    public static Label Label(string text, int size = 18, Color? color = null)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        if (color is { } c) label.AddThemeColorOverride("font_color", c);
        return label;
    }

    public static Button Button(string text, Action onPressed)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(0, 40) };
        button.Pressed += onPressed; // C# events: like appending a callback to a list of listeners
        return button;
    }

    public static LineEdit Input(string placeholder, string text = "") =>
        new() { PlaceholderText = placeholder, Text = text, CustomMinimumSize = new Vector2(320, 40) };

    public static ProgressBar Bar(Color? fill = null)
    {
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 14) };
        if (fill is { } f)
        {
            var style = new StyleBoxFlat { BgColor = f };
            style.SetCornerRadiusAll(4);
            bar.AddThemeStyleboxOverride("fill", style);
        }
        return bar;
    }

    public static VBoxContainer Column(int gap = 12) => WithGap(new VBoxContainer(), gap);
    public static HBoxContainer Row(int gap = 12) => WithGap(new HBoxContainer(), gap);

    private static T WithGap<T>(T box, int gap) where T : BoxContainer
    {
        box.AddThemeConstantOverride("separation", gap);
        return box;
    }

    /// <summary>A panel centred on screen holding <paramref name="content"/>.</summary>
    public static CenterContainer Centered(Control content, float width = 460)
    {
        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(width, 0) };
        panel.AddChild(content);
        center.AddChild(panel);
        return center;
    }

    /// <summary>"1:05:09" or "4:59".</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>"1,234" or "12.5k" style number.</summary>
    public static string Number(double n) => n switch
    {
        >= 1e9 => $"{n / 1e9:0.##}B",
        >= 1e6 => $"{n / 1e6:0.##}M",
        >= 1e5 => $"{n / 1e3:0.#}k",
        _ => n.ToString("#,0"),
    };
}
