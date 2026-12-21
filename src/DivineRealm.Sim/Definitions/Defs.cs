using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Definitions;

// Definitions are the game's fixed rules, loaded from the JSON files in
// DivineRealm.Data/GameData. They never change during play. Realm state
// (Models/) refers to them by Id.
//
// They are `record`s, immutable like frozen dataclasses. `with` makes a modified
// copy, e.g. `wolf with { BirthRatePerYear = 0.5 }`, which is handy in tests.

/// <summary>A civilization stage: its stats, and the conditions a settlement must meet to reach it.</summary>
public sealed record StageDef
{
    public required CivStage Stage { get; init; }
    public required string Name { get; init; }

    /// <summary>Coins per believer per real day (at x1 speed), before stability and bonuses.</summary>
    public required double FaithPerCapitaPerDay { get; init; }

    /// <summary>Food grown per person per season, before biome, season and bonuses.</summary>
    public required double Productivity { get; init; }

    public required double BirthRatePerYear { get; init; }
    public required double DeathRatePerYear { get; init; }

    /// <summary>Multiplies the biome's people-per-km² housing capacity.</summary>
    public required double HousingMultiplier { get; init; }

    public required double KnowledgePerCapitaPerSeason { get; init; }

    // ---- Requirements to ADVANCE INTO this stage ----
    /// <summary>Minimum coins the god pays to bless a ready settlement into this stage (ascend command).
    /// The real price is RealmStats.BlessingCost, which can be higher.</summary>
    public long AscensionCost { get; init; }
    /// <summary>If above 0, a blessing costs at least this many days of the settlement's own
    /// faith (see RealmStats.BlessingCost); AscensionCost is then the minimum price.</summary>
    public double BlessingFaithDays { get; init; }

    /// <summary>The cost as players read it: "free" or "1,500 coins".</summary>
    public string AscensionCostText => AscensionCost == 0 ? "free" : $"{AscensionCost:N0} coins";
    public double MinPopulation { get; init; }
    public double MinKnowledge { get; init; }
    public double MinStability { get; init; }
    /// <summary>Food stock must cover this many seasons of eating.</summary>
    public double MinFoodStockSeasons { get; init; }
    /// <summary>The realm must have at least this many settlements ("laws and trade").</summary>
    public int MinSettlementsInRealm { get; init; }
}

/// <summary>Terrain properties of a biome.</summary>
public sealed record BiomeDef
{
    public required Biome Biome { get; init; }
    public required double VegetationPerKm2 { get; init; }
    /// <summary>Barbarian-level housing capacity; later stages multiply it.</summary>
    public required double PeoplePerKm2 { get; init; }
    /// <summary>Crop multiplier: 1.0 = average farmland.</summary>
    public required double FarmYield { get; init; }
    /// <summary>Relative chance of this biome when generating a realm.</summary>
    public required double GenerationWeight { get; init; }
}

public enum Diet
{
    Grazer,   // eats vegetation
    Predator, // eats other species
}

public sealed record SpeciesDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Diet Diet { get; init; }
    /// <summary>Biomes this species can live in (and where it appears at generation).</summary>
    public required List<Biome> Biomes { get; init; }
    public required double StartDensityPerKm2 { get; init; }
    public required double BirthRatePerYear { get; init; }
    public required double DeathRatePerYear { get; init; }
    /// <summary>Grazers: vegetation eaten per head per season. Predators: meat eaten per head per season.</summary>
    public required double FoodPerSeason { get; init; }
    /// <summary>Species ids this predator eats (empty for grazers).</summary>
    public List<string> Prey { get; init; } = [];
    public bool Huntable { get; init; }
    public double MeatPerHead { get; init; }
    /// <summary>
    /// Predators only: share of a settlement killed per season =
    /// DangerPerSeason × (this predator's head count per km² in the region).
    /// </summary>
    public double DangerPerSeason { get; init; }
}

/// <summary>
/// A cultivated (domestic) animal, kept in herds by a settlement. Unlike wildlife,
/// herds belong to a settlement: they graze the region's plants, give their owners
/// meat (before anyone needs to hunt), and may give a product such as wool.
/// </summary>
public sealed record LivestockDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Biomes where the herd can be kept (the settlement's region).</summary>
    public required List<Biome> Biomes { get; init; }
    public CivStage MinStage { get; init; } = CivStage.Barbarian;
    /// <summary>Herd growth per year when well fed and below capacity.</summary>
    public required double GrowthRatePerYear { get; init; }
    /// <summary>Vegetation eaten per head per season (herds compete with wild grazers).</summary>
    public required double FodderPerSeason { get; init; }
    /// <summary>Meat the owners take per head per season without shrinking the herd.</summary>
    public required double MeatPerHeadPerSeason { get; init; }
    /// <summary>Herd size limit: heads per believer in the owning settlement (herders needed).</summary>
    public required double HeadsPerPerson { get; init; }
    /// <summary>Optional product, e.g. "wool", added to the god's inventory.</summary>
    public string? ProductResourceId { get; init; }
    public double ProductPerHeadPerYear { get; init; }
}

/// <summary>A placeable building or plant: passive effects in a radius, and optional timed output.</summary>
public sealed record BuildingDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>0 = own region only; 1 = also neighbouring regions; and so on.</summary>
    public int Radius { get; init; }
    public List<EffectDef> Effects { get; init; } = [];
    /// <summary>Resource produced on a timer, e.g. "dew". Null = produces nothing.</summary>
    public string? OutputResourceId { get; init; }
    public long OutputAmount { get; init; }
    public double OutputIntervalYears { get; init; }
}

/// <summary>A training method placed on a settlement: turns believers into soldiers.</summary>
public sealed record TrainingDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required int Tier { get; init; }
    /// <summary>Fraction of the population recruited per year.</summary>
    public required double RecruitRatePerYear { get; init; }
    /// <summary>Training makes people hungry for meat: multiplies the meat part of the diet.</summary>
    public required double MeatDemandMultiplier { get; init; }
}

public sealed record GearDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required double PowerMultiplier { get; init; }
}

public sealed record FormationDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required double PowerMultiplier { get; init; }
    public CivStage MinStage { get; init; } = CivStage.Barbarian;
}

public enum ItemCategory
{
    Building,
    Plant,
    Creature,  // wild animals, released into a region
    Livestock, // cultivated animals, given to a settlement
    Training,
    Weapon,
}

/// <summary>A card in the shop.</summary>
public sealed record ShopItemDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required ItemCategory Category { get; init; }
    public required long Price { get; init; }
    /// <summary>The realm's most advanced settlement must have reached this stage to buy it.</summary>
    public CivStage MinStage { get; init; } = CivStage.Barbarian;
    /// <summary>
    /// What placing the card creates: a building id (Building/Plant), species id (Creature),
    /// livestock id (Livestock), training id (Training) or gear id (Weapon).
    /// </summary>
    public required string GrantsId { get; init; }
    /// <summary>Creatures and livestock: how many animals one card gives.</summary>
    public double Quantity { get; init; }
}

public sealed record TalentDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    /// <summary>Effect type boosted; the amount comes from the grade (see BalanceDef.TalentGradeBonusPct).</summary>
    public required EffectType Effect { get; init; }
    /// <summary>Hidden talents are only rolled as a realm's rare second talent.</summary>
    public bool Hidden { get; init; }
}

public enum CommandTarget
{
    None,
    Region,
    Settlement,
}

public enum CommandAction
{
    Modifier,      // applies Effects to the target's region for DurationYears
    FoundCity,     // believers settle the target region from a neighbouring settlement
    ChooseRoad,    // picks the Growth Road (Road) that Tier 10 settlements advance into
}

public sealed record CommandDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required long Cost { get; init; }
    public required CommandTarget Target { get; init; }
    public required CommandAction Action { get; init; }
    public double DurationYears { get; init; }
    public List<EffectDef> Effects { get; init; } = [];
    /// <summary>ChooseRoad only: Cultivation, Martial or Machine.</summary>
    public CivStage? Road { get; init; }
    public CivStage MinStage { get; init; } = CivStage.Barbarian;
}

public sealed record ResourceDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required long SellPrice { get; init; }
}

public enum EventKind
{
    Plague,      // kills Magnitude of a settlement (reduced by disease resistance, worse when crowded)
    Harvest,     // adds Magnitude × a year of food
    Drought,     // destroys Magnitude of a region's vegetation
    BeastAttack, // kills Magnitude of a settlement
    Blessing,    // adds Magnitude to stability
    Fire,        // destroys Magnitude of a settlement's food stock
}

public sealed record EventDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required EventKind Kind { get; init; }
    public required double ChancePerYear { get; init; }
    public required double Magnitude { get; init; }
    /// <summary>Chronicle text. {settlement} and {region} are replaced with names.</summary>
    public required string Message { get; init; }
}

/// <summary>A time speed, the share of faith (0..1) it uses while running, and the stage that unlocks it.</summary>
public sealed record SpeedOptionDef
{
    public required int Multiplier { get; init; }
    public required double FaithShare { get; init; }
    /// <summary>The speed can be chosen once any settlement has reached this stage. Not `required`:
    /// a missing value means Barbarian (always open). C# vs Python: like a dataclass field with a default.</summary>
    public CivStage UnlockStage { get; init; } = CivStage.Barbarian;
}
