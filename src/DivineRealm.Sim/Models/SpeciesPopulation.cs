namespace DivineRealm.Sim.Models;

/// <summary>
/// How many of one species live in one region. What the species eats, how fast it
/// breeds, and so on live in its definition in the game data, looked up by
/// <see cref="SpeciesId"/>.
/// </summary>
public sealed class SpeciesPopulation
{
    /// <summary>Id of the species definition, e.g. "deer" or "wolf".</summary>
    public required string SpeciesId { get; init; }
    public required string RegionId { get; init; }

    /// <summary>Head count. A double for smooth growth; 0 means locally extinct.</summary>
    public required double Count { get; set; }
}
