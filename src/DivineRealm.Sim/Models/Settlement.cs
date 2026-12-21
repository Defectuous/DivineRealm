namespace DivineRealm.Sim.Models;

/// <summary>
/// A group of believers living in one place. Believers are tracked as numbers per
/// settlement, never as individuals, so a realm with millions of people stays cheap
/// to simulate.
/// </summary>
public sealed class Settlement
{
    public required string Id { get; init; }
    public required string Name { get; set; }

    /// <summary>The region this settlement is in.</summary>
    public required string RegionId { get; init; }

    /// <summary>
    /// Number of people. A double, because growth adds fractions each season
    /// (0.4 of a person this season, 0.7 the next). The UI shows it rounded.
    /// </summary>
    public required double Population { get; set; }

    public CivStage Stage { get; set; } = CivStage.Barbarian;

    /// <summary>Stored food in whole units. Resources are always integers.</summary>
    public long FoodStock { get; set; }

    /// <summary>0.0 (collapse / civil war) to 1.0 (perfectly stable).</summary>
    public double Stability { get; set; } = 1.0;

    /// <summary>Accumulated knowledge; needed to advance to later stages.</summary>
    public double Knowledge { get; set; }

    /// <summary>Training method placed on this settlement, or null. Turns believers into soldiers.</summary>
    public string? TrainingId { get; set; }

    /// <summary>Fraction of a soldier trained so far (carried between seasons).</summary>
    public double RecruitProgress { get; set; }

    /// <summary>
    /// True once the chronicle has announced this settlement is ready for its next stage.
    /// Settlements never advance alone: the god must bless them (the ascend action).
    /// </summary>
    public bool AscensionAnnounced { get; set; }
}
