namespace DivineRealm.Sim.Models;

/// <summary>
/// A building the god has placed into the realm. Its output and timer length come
/// from the building definition, looked up by <see cref="BuildingId"/>.
/// </summary>
public sealed class PlacedBuilding
{
    /// <summary>Unique id of this particular building, e.g. "b-3".</summary>
    public required string Id { get; init; }

    /// <summary>Id of the building definition, e.g. "moon_pool".</summary>
    public required string BuildingId { get; init; }

    public required string RegionId { get; init; }

    /// <summary>The tick at which it was placed.</summary>
    public long PlacedAtTick { get; init; }

    /// <summary>
    /// The tick at which it next produces output. Storing an absolute tick, rather
    /// than a countdown, makes offline catch-up simple: produce whenever
    /// Tick reaches NextOutputTick.
    /// </summary>
    public long NextOutputTick { get; set; }
}
