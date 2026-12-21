namespace DivineRealm.Sim.Definitions;

/// <summary>
/// Everything that can modify the simulation. Buildings, talents and divine commands
/// all describe their bonuses as a list of these, so adding a new building
/// never needs new code: just new JSON.
/// "Pct" effects are percentages: Amount 10 means +10%.
/// </summary>
public enum EffectType
{
    FoodProductionPct,      // crops grown by settlements
    VegetationCapacityPct,  // how much plant life a region can hold
    VegetationRegrowthPct,  // how fast plant life regrows
    BirthRatePct,           // believer births
    DiseaseResistancePct,   // reduces disease and plague deaths (100 = immune)
    FaithPct,               // coins from faith
    KnowledgePct,           // knowledge gained per season
    StabilityPerSeason,     // flat stability change each season (0.01 = +1 point)
    SpoilageReductionPct,   // reduces stored food rotting
    DefensePct,             // defense multiplier for battles
    RecruitRatePct,         // soldiers trained per season
    HuntingBan,             // any amount > 0: believers won't hunt here
}

/// <summary>One effect, e.g. { "type": "FaithPct", "amount": 10 }.</summary>
public sealed record EffectDef
{
    public required EffectType Type { get; init; }
    public required double Amount { get; init; }
}

/// <summary>
/// Sum of all active effects on one region. Indexed by effect type:
/// <c>mods[EffectType.FaithPct]</c> gives the total faith bonus there.
/// </summary>
public sealed class Modifiers
{
    // One slot per EffectType. Enum members are ints underneath (0, 1, 2...),
    // so they can index an array directly.
    private readonly double[] _values = new double[Enum.GetValues<EffectType>().Length];

    // C# vs Python: an "indexer" lets an object be used with [ ], like
    // defining __getitem__ / __setitem__.
    public double this[EffectType type]
    {
        get => _values[(int)type];
        set => _values[(int)type] = value;
    }

    public void Add(EffectDef effect) => _values[(int)effect.Type] += effect.Amount;

    public void Add(EffectType type, double amount) => _values[(int)type] += amount;

    /// <summary>Turns a percentage bonus into a multiplier: +25% → 1.25, -30% → 0.70.</summary>
    public double Multiplier(EffectType type) => Math.Max(0, 1 + this[type] / 100.0);
}
