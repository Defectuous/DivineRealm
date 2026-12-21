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

    // ---- World map ----
    /// <summary>Roughly how many km² one land hex covers; bigger realms get more hexes.</summary>
    public required double HexAreaKm2 { get; init; }
    public required int MinLandHexes { get; init; }
    public required int MaxLandHexes { get; init; }
    /// <summary>Bonuses from geography (rivers, coast, mountains...).</summary>
    public required List<TerrainEffectDef> TerrainEffects { get; init; }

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
    /// <summary>Real minutes per season at x1.</summary>
    public required double SeasonRealMinutes { get; init; }
    /// <summary>The most seasons one offline catch-up will simulate.</summary>
    public required long MaxCatchUpSeasons { get; init; }
    /// <summary>New realms run at this speed for free until their first blessing.</summary>
    public required int FreeStartSpeed { get; init; }

    /// <summary>Seasons per real day at x1 (96 for 15-minute seasons). Computed, not in the JSON.</summary>
    // C# vs Python: an expression-bodied property (`=>`) is computed on every read, like @property.
    public double TicksPerRealDay => 24 * 60 / SeasonRealMinutes;

    // ---- Military ----
    /// <summary>Power multiplier per unit tier; index 0 = tier 1.</summary>
    public required List<double> TierPowerMultipliers { get; init; }
    public required double SoldierDeathRatePerYear { get; init; }
    /// <summary>A settlement stops recruiting once its soldiers reach this share of its believers.</summary>
    public required double MaxSoldierShare { get; init; }
    /// <summary>Battles, raids and fallen worlds (see Combat/BattleSystem.cs).</summary>
    public required CombatDef Combat { get; init; }
    /// <summary>The pool of NPC gods (see Ai/NpcGods.cs).</summary>
    public required NpcGodsDef NpcGods { get; init; }

    // ---- Chronicle ----
    public required int ChronicleLength { get; init; }
}

/// <summary>NPC gods: how many, how they play, and how often they raid players.</summary>
public sealed record NpcGodsDef
{
    /// <summary>NPC worlds kept in the pool; a fallen one is replaced by a newborn god.</summary>
    public required int PoolSize { get; init; }
    /// <summary>Each new NPC god picks one of these as the fastest speed it will use.</summary>
    public required List<int> SpeedCaps { get; init; }
    public required double MilitaryShareMin { get; init; }
    public required double MilitaryShareMax { get; init; }
    public required List<string> Titles { get; init; }
    /// <summary>Chance per realm year (of the player's realm) that a rival raids, at aggression 1.</summary>
    public required double RaidChancePerYear { get; init; }
    /// <summary>At most one NPC raid on a player per this many real hours.</summary>
    public required double MinHoursBetweenRaids { get; init; }
    /// <summary>A raiding party is sized to this range of the target's defence (×0.6 .. ×1.2),
    /// so early raids are beatable and teach the player to defend.</summary>
    public required double RaidPowerMin { get; init; }
    public required double RaidPowerMax { get; init; }
}

/// <summary>How battles are fought and what they cost. In balance.json under "combat".</summary>
public sealed record CombatDef
{
    /// <summary>Every believer in the attacked region fights as this much power (a militia),
    /// so a realm with no army isn't defenceless.</summary>
    public required double MilitiaPowerPerCapita { get; init; }
    /// <summary>Units stationed in other regions rush in at this share of their power.</summary>
    public required double ReinforcementShare { get; init; }
    /// <summary>The dice: the power ratio is multiplied by a random factor between
    /// 1/(1+DiceSpread) and 1+DiceSpread (evenly on a log scale), so upsets can happen.</summary>
    public required double DiceSpread { get; init; }
    /// <summary>Possible results, checked from the highest MinRatio down.</summary>
    public required List<BattleOutcomeDef> Outcomes { get; init; }
    /// <summary>When a world falls, the winner takes this share of its coins (and all its
    /// stored resources and cards).</summary>
    public required double FallenWorldCoinShare { get; init; }
    /// <summary>Battle reports each realm keeps (oldest dropped first).</summary>
    public required int ReportsKept { get; init; }
    /// <summary>A world falls when it loses a battle and its soldiers left are fewer than this
    /// share of the attacker's surviving soldiers: it can no longer resist.</summary>
    public required double FallWhenDefendersBelowShare { get; init; }
    /// <summary>Realms below this stage can't be raided (or raid): a newcomer shield.</summary>
    public required Models.CivStage RaidableFromStage { get; init; }
}

/// <summary>
/// One row of the battle outcome table. The first row (highest MinRatio) whose MinRatio
/// is at most the rolled power ratio (attack ÷ defence) is the result.
/// Losses are percentages of the soldiers that fought; the rest only apply when the
/// attacker wins, to the attacked region.
/// </summary>
public sealed record BattleOutcomeDef
{
    public required string Name { get; init; }
    public required double MinRatio { get; init; }
    public required bool AttackerWins { get; init; }
    public required double AttackerLossPct { get; init; }
    public required double DefenderLossPct { get; init; }
    /// <summary>Share of the defender's coins and stored resources carried off.</summary>
    public required double LootPct { get; init; }
    /// <summary>Share of the believers in the attacked region killed.</summary>
    public required double PopulationLossPct { get; init; }
    /// <summary>Chance (0..1) that each building in the attacked region is destroyed.</summary>
    public required double BuildingLossChance { get; init; }
}

/// <summary>
/// A bonus a region gets from its geography. The bonus grows with the share of the
/// region's hexes that have the feature: amount = share × PctAtFullShare, capped at MaxPct.
/// Example: River, FoodProductionPct, 100, 25 → a region with a river through 15% of its
/// hexes grows 15% more food; through 40%, the cap gives +25%.
/// </summary>
public sealed record TerrainEffectDef
{
    public required Models.TerrainFeature Feature { get; init; }
    public required EffectType Effect { get; init; }
    public required double PctAtFullShare { get; init; }
    public required double MaxPct { get; init; }

    /// <summary>The bonus for a region with these features (0 if it has none).</summary>
    public double AmountFor(Models.RegionFeatures features) =>
        Math.Min(MaxPct, features.Share(Feature) * PctAtFullShare);
}
