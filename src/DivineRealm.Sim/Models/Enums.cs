namespace DivineRealm.Sim.Models;

// C# vs Python: an `enum` is like Python's `enum.Enum`, but each member is really
// an int underneath (Spring = 0, Summer = 1, ...). We save enums to JSON as their
// names ("Winter"), not their numbers, so save files stay readable and reordering
// an enum can't silently corrupt old saves.

/// <summary>The four seasons. One simulation tick = one season = one real hour at x1 speed.</summary>
public enum Season
{
    Spring,
    Summer,
    Autumn,
    Winter,
}

/// <summary>Terrain type of a region. Drives carrying capacity and which species can live there.</summary>
public enum Biome
{
    Grassland,
    Forest,
    Mountain,
    Desert,
    Tundra,
    Wetland,
    Coast,
}

/// <summary>
/// A settlement's civilization stage. Faith per person rises steeply with each stage.
/// The last three are the mutually exclusive Growth Road paths after Tier 10.
/// </summary>
public enum CivStage
{
    Barbarian,
    Ancient,
    Mortal,
    Tier1,
    Tier2,
    Tier3,
    Tier4,
    Tier5,
    Tier6,
    Tier7,
    Tier8,
    Tier9,
    Tier10,
    Cultivation,
    Martial,
    Machine,
}

/// <summary>Quality grade of a realm talent, F (weakest) to S (strongest).</summary>
public enum TalentGrade
{
    F,
    E,
    D,
    C,
    B,
    A,
    S,
}
