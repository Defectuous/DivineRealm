using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Ui;

/// <summary>The realm's history, newest at the bottom, like the CLI's "log".</summary>
public partial class ChroniclePanel : PanelContainer
{
    private readonly RichTextLabel _text;

    public ChroniclePanel(GameSession session)
    {
        var column = new VBoxContainer();
        column.AddChild(Kit.Label("Chronicle", Kit.Gold, 18));

        _text = new RichTextLabel
        {
            BbcodeEnabled = true,     // allows [color=...] tags, like a tiny HTML
            ScrollFollowing = true,   // stay scrolled to the newest line
            SelectionEnabled = true,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _text.AddThemeFontSizeOverride("normal_font_size", 14);
        column.AddChild(_text);

        AddChild(Kit.Card(column));
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        foreach (ChronicleEntry e in session.Realm.Chronicle.TakeLast(60))
            Append(e);
        session.NewEntries += entries =>
        {
            foreach (ChronicleEntry e in entries) Append(e);
        };
        // Results of the god's own actions ("Bought 1× Shrine", "Not enough coins").
        session.ActionDone += (result, wroteChronicle) =>
        {
            if (!wroteChronicle) Note(result.Message, result.Success ? Kit.Good : Kit.Bad);
        };
    }

    /// <summary>Adds a plain message that isn't part of the realm's history (e.g. "welcome back").</summary>
    public void Note(string text, Color color) =>
        _text.AppendText($"[color=#{color.ToHtml(false)}]{Escape(text)}[/color]\n");

    private void Append(ChronicleEntry e)
    {
        // Highlight what needs the god's attention.
        Color color = e.Text.Contains("awaits your blessing") ? Kit.Blessing
            : e.Text.Contains("By your blessing") ? Kit.Gold
            : e.Text.Contains("died") || e.Text.Contains("killed") || e.Text.Contains("abandoned") || e.Text.Contains("extinct") ? Kit.Bad
            : Kit.Text;
        _text.AppendText($"[color=#{Kit.Dim.ToHtml(false)}]{Realm.FormatTick(e.Tick)}[/color]  [color=#{color.ToHtml(false)}]{Escape(e.Text)}[/color]\n");
    }

    // Square brackets would be read as BBCode tags; [lb] is BBCode for a literal "[".
    private static string Escape(string text) => text.Replace("[", "[lb]");
}
