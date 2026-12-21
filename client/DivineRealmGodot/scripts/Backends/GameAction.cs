namespace DivineRealm.Client.Backends;

/// <summary>
/// Something the god does, as data: "buy shrine ×1", "ascend s2". The local backend runs
/// it with GodActions; the online backend sends it to the server.
///
/// C# vs Python: these are "records" (like frozen dataclasses) nested in a common base
/// type, similar to a tagged union. Code handles them with `switch` pattern matching,
/// like Python 3.10's `match action: case Buy(item_id, qty): ...`.
/// </summary>
public abstract record GameAction
{
    public sealed record Buy(string ItemId, int Quantity = 1) : GameAction;
    public sealed record Place(string ItemId, string TargetId) : GameAction;
    public sealed record Sell(string Id, long Quantity) : GameAction;
    public sealed record Ascend(string SettlementId) : GameAction;
    public sealed record Command(string CommandId, string? TargetId) : GameAction;
    public sealed record Speed(int Multiplier) : GameAction;
    public sealed record Formation(string UnitId, string FormationId) : GameAction;
    /// <summary>Attack an NPC god (online only) with these army units.</summary>
    public sealed record Raid(Guid NpcId, IReadOnlyList<string> UnitIds) : GameAction;
}
