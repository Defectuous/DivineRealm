using Godot;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Ui;

/// <summary>
/// The Work window, like RimWorld's Work tab: one row per believer, one column per kind of
/// work. Each cell is a priority: 1 is done first, 4 last, and blank means never. Left-click
/// raises the priority (4 → 3 → 2 → 1), right-click lowers it (1 → 2 → 3 → 4 → never).
/// </summary>
public partial class WorkWindow : PanelContainer
{
    private static readonly WorkType[] Works = Enum.GetValues<WorkType>();

    private readonly Action<int, WorkType, int> _setPriority;
    private readonly GridContainer _grid = new() { Columns = Works.Length + 1 };
    private readonly Dictionary<(int Pawn, WorkType Work), int> _pending = new(); // sent but not yet confirmed
    private List<PawnView> _pawns = new();
    private string _shownKey = "";

    public WorkWindow(Action<int, WorkType, int> setPriority, Action close)
    {
        _setPriority = setPriority;
        AddThemeStyleboxOverride("panel", Kit.Glass(18, 14, 0.95f));
        VBoxContainer column = Kit.Column(10);
        AddChild(column);

        HBoxContainer header = Kit.Row(12);
        Label title = Kit.Label("Work", 22, Kit.Gold);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(Kit.FlatButton("Close", close));
        column.AddChild(header);
        column.AddChild(Kit.Label("1 = do first … 4 = do last, blank = never.  Left-click raises, right-click lowers.", 13, Kit.Dim));

        _grid.AddThemeConstantOverride("h_separation", 6);
        _grid.AddThemeConstantOverride("v_separation", 4);
        column.AddChild(_grid);
        Visible = false;
    }

    public void ShowPawns(IReadOnlyList<PawnView> pawns)
    {
        _pawns = pawns.ToList();
        // Forget pending changes the server has now confirmed.
        foreach (var key in _pending.Keys.ToList())
            if (_pawns.FirstOrDefault(p => p.Id == key.Pawn) is not { } p || p.Priorities[(int)key.Work] == _pending[key]) _pending.Remove(key);

        string key2 = string.Join(";", _pawns.Select(p => $"{p.Id}:{string.Join(",", p.Priorities)}")) + "|" + string.Join(";", _pending.Select(kv => $"{kv.Key}={kv.Value}"));
        if (key2 == _shownKey) return; // nothing changed: don't rebuild under the mouse
        _shownKey = key2;
        Rebuild();
    }

    private void Rebuild()
    {
        foreach (Node child in _grid.GetChildren()) child.QueueFree();

        _grid.AddChild(new Control());
        foreach (WorkType work in Works)
        {
            Label h = Kit.Label(work.ToString(), 14, Kit.Dim);
            h.HorizontalAlignment = HorizontalAlignment.Center;
            h.CustomMinimumSize = new Vector2(64, 0);
            _grid.AddChild(h);
        }

        foreach (PawnView pawn in _pawns)
        {
            Label name = Kit.Label(pawn.Name, 16);
            name.CustomMinimumSize = new Vector2(110, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            _grid.AddChild(name);
            foreach (WorkType work in Works)
            {
                int priority = _pending.GetValueOrDefault((pawn.Id, work), pawn.Priorities[(int)work]);
                var cell = new Button
                {
                    Text = priority == 0 ? "" : priority.ToString(),
                    CustomMinimumSize = new Vector2(64, 32),
                    FocusMode = FocusModeEnum.None,
                    TooltipText = $"{pawn.Name}: {work} skill {SkillFor(pawn, work)}",
                };
                cell.AddThemeColorOverride("font_color", priority switch { 1 => Kit.Good, 2 => Kit.Text, 3 => Kit.Dim, _ => new Color("7a776f") });
                int pawnId = pawn.Id;
                cell.GuiInput += e =>
                {
                    if (e is not InputEventMouseButton { Pressed: true } click) return;
                    int now = _pending.GetValueOrDefault((pawnId, work), _pawns.First(p => p.Id == pawnId).Priorities[(int)work]);
                    int next = click.ButtonIndex switch
                    {
                        MouseButton.Left => now switch { 0 => 4, 1 => 1, _ => now - 1 },
                        MouseButton.Right => now switch { 0 => 0, 4 => 0, _ => now + 1 },
                        _ => now,
                    };
                    cell.AcceptEvent();
                    if (next == now) return;
                    _pending[(pawnId, work)] = next;
                    _setPriority(pawnId, work, next);
                    ShowPawns(_pawns);
                };
                _grid.AddChild(cell);
            }
        }
    }

    private static string SkillFor(PawnView pawn, WorkType work) => work switch
    {
        WorkType.Guard => pawn.Skills[(int)Skill.Fighting].ToString(),
        WorkType.Build => pawn.Skills[(int)Skill.Building].ToString(),
        WorkType.Farm => pawn.Skills[(int)Skill.Farming].ToString(),
        WorkType.Hunt => pawn.Skills[(int)Skill.Hunting].ToString(),
        WorkType.Gather => pawn.Skills[(int)Skill.Gathering].ToString(),
        _ => "-",
    };
}
