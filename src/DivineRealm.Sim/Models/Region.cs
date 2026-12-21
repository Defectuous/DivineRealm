namespace DivineRealm.Sim.Models;

/// <summary>
/// One area of a realm. A realm is a graph of regions: each lists its neighbours,
/// which is how migration, founding new towns and "do not hunt in X" find places.
/// </summary>
public sealed class Region
{
    // C# vs Python: `{ get; init; }` is a property that can be set only while the
    // object is being created, then becomes read-only. `required` means the
    // compiler rejects any `new Region { ... }` that forgets to set it. Python
    // dataclasses get the same thing from fields without defaults.
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required Biome Biome { get; init; }

    /// <summary>Land area in km². The realm's total size is the sum over its regions.</summary>
    public required double AreaKm2 { get; init; }

    /// <summary>Ids of regions that share a border with this one.</summary>
    // `= []` gives an empty list by default, like `field(default_factory=list)`.
    public List<string> NeighborIds { get; init; } = [];

    /// <summary>
    /// Plant life currently standing in the region (fodder units). Grazers eat it;
    /// it regrows each season up to the biome's capacity.
    /// </summary>
    public double Vegetation { get; set; }

    /// <summary>
    /// The region's geography (rivers, coast, hills...), summarised from the realm's
    /// <see cref="WorldMap"/>. Gives terrain bonuses. Null only for a realm whose map
    /// hasn't been built yet.
    /// </summary>
    public RegionFeatures? Features { get; set; }
}
