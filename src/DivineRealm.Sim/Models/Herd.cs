namespace DivineRealm.Sim.Models;

/// <summary>
/// Cultivated animals kept by one settlement, e.g. 120 sheep of Ashford.
/// Their rules (growth, fodder, meat, product) come from the livestock definition.
/// </summary>
public sealed class Herd
{
    /// <summary>Id of the livestock definition, e.g. "sheep".</summary>
    public required string LivestockId { get; init; }

    /// <summary>The settlement that owns and tends the herd.</summary>
    public required string SettlementId { get; set; }

    public required double Count { get; set; }

    /// <summary>Fraction of a product unit made so far (carried between seasons).</summary>
    public double ProductProgress { get; set; }
}
