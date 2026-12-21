namespace DivineRealm.Sim.Models;

/// <summary>
/// What happened in one battle, as one side saw it. Both realms get a copy; the copies
/// differ only in <see cref="YouAttacked"/> and <see cref="Tick"/> (each realm's own date).
/// </summary>
// C# vs Python: a `record` is like a frozen @dataclass: value equality, and `with`
// makes a changed copy (like dataclasses.replace). `init` properties can only be set
// when the object is created.
public sealed record BattleReport
{
    public required string Id { get; init; }
    /// <summary>Real time of the battle (UTC). Realms run at different speeds, so this is
    /// the only clock both sides share.</summary>
    public required DateTimeOffset RealUtc { get; init; }
    /// <summary>The tick of the realm holding this copy when the battle happened.</summary>
    public required long Tick { get; init; }
    /// <summary>True in the attacker's copy, false in the defender's.</summary>
    public required bool YouAttacked { get; init; }

    public required string AttackerRealmId { get; init; }
    public required string AttackerName { get; init; }
    public required string DefenderRealmId { get; init; }
    public required string DefenderName { get; init; }
    /// <summary>The attacked region (in the defender's realm).</summary>
    public required string RegionName { get; init; }

    public required double AttackPower { get; init; }
    public required double DefencePower { get; init; }
    /// <summary>The dice's factor on the power ratio (1 = no luck either way).</summary>
    public required double Luck { get; init; }
    public required string Outcome { get; init; }
    public required bool AttackerWon { get; init; }

    public required int AttackerSoldiersLost { get; init; }
    public required int DefenderSoldiersLost { get; init; }
    public long CoinsLooted { get; init; }
    public Dictionary<string, long> ResourcesLooted { get; init; } = [];
    public long BelieversKilled { get; init; }
    public List<string> BuildingsDestroyed { get; init; } = [];

    /// <summary>The defender had no soldiers left and lost: its world fell to the attacker.</summary>
    public bool WorldFell { get; init; }
    /// <summary>Coins taken from the fallen world (on top of CoinsLooted).</summary>
    public long SpoilsCoins { get; init; }
    /// <summary>Cards taken from the fallen world.</summary>
    public Dictionary<string, int> SpoilsCards { get; init; } = [];
}
