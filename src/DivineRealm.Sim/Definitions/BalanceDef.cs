namespace DivineRealm.Sim.Definitions;

/// <summary>
/// Global tuning numbers, loaded from balance.json. Every magic number in the
/// simulation lives here, so balance can be changed without recompiling.
/// Season arrays are ordered Spring, Summer, Autumn, Winter.
/// </summary>
public sealed record BalanceDef
{
    // ---- Realm generation ----
    public required long StartingCoins { get; init; }
    public required double RealmAreaMinKm2 { get; init; }
    public required double RealmAreaMaxKm2 { get; init; }
    public required int RegionCountMin { get; init; }
    public required int RegionCountMax { get; init; }
    public required int StartingPopulationMin { get; init; }
    public required int StartingPopulationMax { get; init; }
    public required double HiddenTalentChance { get; init; }
    /// <summary>Relative odds of rolling each talent grade, F..S (7 values).</summary>
    public required List<double> TalentGradeWeights { get; init; }
    /// <summary>Bonus % granted by each talent grade, F..S (7 values).</summary>
    public required List<double> TalentGradeBonusPct { get; init; }

    // ---- Ecosystem ----
    public required double VegetationRegrowthPerSeason { get; init; }
    public required List<double> SeasonRegrowthFactors { get; init; }
    /// <summary>Spread of animal births over the year; should sum to 4.</summary>
    public required List<double> SeasonBirthFactors { get; init; }
    /// <summary>Vegetation never falls below this fraction of capacity (roots and seeds survive).</summary>
    public required double VegetationSeedBank { get; init; }
    /// <summary>Share of standing vegetation grazers can reach per season.</summary>
    public required double MaxGrazingFraction { get; init; }
    public required double MaxPredationFraction { get; init; }
    public required double AnimalStarvationPerSeason { get; init; }
    public required double ExtinctionThreshold { get; init; }

    // ---- Believers ----
    public required double FoodPerPersonPerSeason { get; init; }
    public required double MeatShareOfDiet { get; init; }
    public required List<double> SeasonFarmFactors { get; init; }
    public required double FoodSpoilagePerSeason { get; init; }
    public required double MaxHuntFraction { get; init; }
    public required double FamineDeathRate { get; init; }
    public required double FamineStabilityLoss { get; init; }
    /// <summary>Crowding (population ÷ housing) above which disease starts.</summary>
    public required double DiseaseCrowdingThreshold { get; init; }
    public required double DiseaseRatePerCrowding { get; init; }
    public required double StabilityRecoveryRate { get; init; }
    public required double CrowdingStabilityPenalty { get; init; }

    // ---- Settlements spreading ----
    public required double FoundingCrowding { get; init; }
    public required double FoundingChancePerSeason { get; init; }
    public required double MinPopulationToFound { get; init; }
    public required double FoundingPopulationShare { get; init; }
    /// <summary>A settlement needs this many people to send settlers when the god commands "found a new city".</summary>
    public required double MinPopulationForCommandFounding { get; init; }
    public required double CivilConflictStability { get; init; }
    public required double CivilConflictChancePerSeason { get; init; }
    public required double CivilConflictDeathRate { get; init; }

    // ---- Economy ----
    public required double DemigodFaithPerDay { get; init; }
    public required double CardSellbackFraction { get; init; }
    public required double MaxOfflineDays { get; init; }
    public required List<SpeedOptionDef> SpeedOptions { get; init; }

    // ---- Military ----
    /// <summary>Power multiplier per unit tier; index 0 = tier 1.</summary>
    public required List<double> TierPowerMultipliers { get; init; }
    public required double SoldierDeathRatePerYear { get; init; }

    // ---- Chronicle ----
    public required int ChronicleLength { get; init; }
}
