using Godot;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Ui;

/// <summary>
/// Details of the selected believer: health and needs, skills, and their work priorities.
/// Priorities work like RimWorld's: 1 is done first, 4 last, and "–" (0) never. Clicking a
/// priority steps it 1 → 2 → 3 → 4 → – → 1.
/// </summary>
public partial class PawnPanel : VBoxContainer
{
    private static readonly WorkType[] Works = Enum.GetValues<WorkType>();

    private readonly Action<int, WorkType, int> _setPriority;
    private readonly Label _title = Kit.Label("", 17, Kit.Gold);
    private readonly ProgressBar _health = Kit.Bar(Kit.Good), _food = Kit.Bar(new Color("e3b65b")), _rest = Kit.Bar(Kit.Boost), _worship = Kit.Bar(new Color("c9a0ff"));
    private readonly Label _skills = Kit.Label("", 14, Kit.Dim);
    private readonly Button[] _priorityButtons;
    private PawnView? _pawn;

    public PawnPanel(Action<int, WorkType, int> setPriority)
    {
        _setPriority = setPriority;
        AddThemeConstantOverride("separation", 4);
        AddChild(_title);

        var needs = new GridContainer { Columns = 2 };
        needs.AddThemeConstantOverride("h_separation", 10);
        foreach ((string name, ProgressBar bar) in new[] { ("Health", _health), ("Food", _food), ("Rest", _rest), ("Worship", _worship) })
        {
            needs.AddChild(Kit.Label(name, 13, Kit.Dim));
            bar.CustomMinimumSize = new Vector2(280, 10);
            bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            needs.AddChild(bar);
        }
        AddChild(needs);
        _skills.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(_skills);

        AddChild(Kit.Label("Work priority (1 first … 4 last, – never)", 13, Kit.Dim));
        var grid = new GridContainer { Columns = Works.Length };
        grid.AddThemeConstantOverride("h_separation", 4);
        foreach (WorkType work in Works)
        {
            Label header = Kit.Label(work.ToString(), 12, Kit.Dim);
            header.HorizontalAlignment = HorizontalAlignment.Center;
            header.CustomMinimumSize = new Vector2(58, 0);
            grid.AddChild(header);
        }
        _priorityButtons = new Button[Works.Length];
        for (int w = 0; w < Works.Length; w++)
        {
            WorkType work = Works[w];
            var button = new Button { CustomMinimumSize = new Vector2(58, 30), FocusMode = FocusModeEnum.None };
            button.Pressed += () => Step(work);
            _priorityButtons[w] = button;
            grid.AddChild(button);
        }
        AddChild(grid);
        Visible = false;
    }

    public void ShowPawn(PawnView? pawn)
    {
        _pawn = pawn;
        Visible = pawn is not null;
        if (pawn is null) return;

        _title.Text = $"{pawn.Name}, {pawn.Age}  ·  {pawn.Activity}" + (pawn.CarryCount is { } n ? $" (carrying {n} {pawn.CarryKind?.ToLower()})" : "");
        _health.Value = pawn.Health;
        _food.Value = pawn.Food;
        _rest.Value = pawn.Rest;
        _worship.Value = pawn.Worship;
        _skills.Text = "Skills: " + string.Join("  ", Enum.GetValues<Skill>().Select(s => $"{s} {pawn.Skills[(int)s]}"));
        for (int w = 0; w < Works.Length; w++)
        {
            int p = pawn.Priorities[(int)Works[w]];
            _priorityButtons[w].Text = p == 0 ? "–" : p.ToString();
        }
    }

    private void Step(WorkType work)
    {
        if (_pawn is null) return;
        int now = _pawn.Priorities[(int)work];
        int next = now switch { 0 => 1, 4 => 0, _ => now + 1 };
        _pawn.Priorities[(int)work] = next; // show it at once; the server's answer confirms it
        _priorityButtons[Array.IndexOf(Works, work)].Text = next == 0 ? "–" : next.ToString();
        _setPriority(_pawn.Id, work, next);
    }
}
