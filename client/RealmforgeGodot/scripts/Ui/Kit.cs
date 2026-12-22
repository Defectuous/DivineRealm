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

    /// <summary>A dark, slightly see-through panel that floats over the map.</summary>
    public static StyleBoxFlat Glass(int marginX = 10, int marginY = 6, float alpha = 0.88f)
    {
        var style = new StyleBoxFlat { BgColor = new Color(0.07f, 0.08f, 0.11f, alpha), BorderColor = new Color(1, 1, 1, 0.08f) };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        style.ContentMarginLeft = style.ContentMarginRight = marginX;
        style.ContentMarginTop = style.ContentMarginBottom = marginY;
        return style;
    }

    /// <summary>A panel using <see cref="Glass"/>.</summary>
    public static PanelContainer GlassPanel(int marginX = 10, int marginY = 6)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Glass(marginX, marginY));
        return panel;
    }

    /// <summary>
    /// Pins a control to a point of its parent: <paramref name="anchor"/> is that point as a
    /// fraction of the parent's size (0,0 top-left … 1,1 bottom-right), <paramref name="offset"/>
    /// moves it in pixels, and the grow directions say which way it extends as it sizes to
    /// its content (Begin = up/left, End = down/right, Both = centred).
    /// </summary>
    public static T Place<T>(T control, Vector2 anchor, Vector2 offset, Control.GrowDirection horizontal, Control.GrowDirection vertical) where T : Control
    {
        control.AnchorLeft = control.AnchorRight = anchor.X;
        control.AnchorTop = control.AnchorBottom = anchor.Y;
        control.OffsetLeft = control.OffsetRight = offset.X;
        control.OffsetTop = control.OffsetBottom = offset.Y;
        control.GrowHorizontal = horizontal;
        control.GrowVertical = vertical;
        return control;
    }

    /// <summary>A button that never takes keyboard focus (so W A S D keep panning the map).</summary>
    public static Button FlatButton(string text, Action onPressed, int fontSize = 16)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 34) };
        button.AddThemeFontSizeOverride("font_size", fontSize);
        button.Pressed += onPressed;
        return button;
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
