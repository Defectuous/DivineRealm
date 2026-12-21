namespace DivineRealm.Sim.Models;

/// <summary>
/// A group of soldiers of one kind. Power = count × tier multiplier × gear multiplier
/// × formation multiplier. The multipliers come from the game data; combat is a later step.
/// </summary>
public sealed class ArmyUnit
{
    public required string Id { get; init; }
    public required string Name { get; set; }

    /// <summary>Region where the unit is stationed.</summary>
    public required string RegionId { get; set; }

    /// <summary>Soldiers alive. Losses are replaced only by births or purchases.</summary>
    public required int Count { get; set; }

    /// <summary>Training tier, 1 and up.</summary>
    public int Tier { get; set; } = 1;

    /// <summary>
    /// Id of the equipped weapon/gear definition, or null if the unit has none.
    /// </summary>
    // C# vs Python: `string?` means "a string or null", like Optional[str].
    // A plain `string` promises it is never null, and the compiler warns if code
    // could put null there or uses a `string?` without checking it first.
    public string? GearId { get; set; }

    /// <summary>Id of the formation definition, e.g. "line" or "phalanx".</summary>
    public string FormationId { get; set; } = "line";

    /// <summary>Settlement that trains and feeds this unit, or null if it has none.</summary>
    public string? HomeSettlementId { get; set; }

    /// <summary>Set while this unit is a raiding party split off another unit; it rejoins
    /// that unit after the battle (see NpcGods.Regroup).</summary>
    public string? DetachedFromId { get; set; }
}
