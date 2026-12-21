using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Definitions;

/// <summary>
/// All game definitions in one place. The simulation receives one of these and
/// looks things up in it ("what does a wolf eat?").
///
/// Lists keep the order of the JSON files. Simulation code always loops over
/// the lists, never over dictionaries, so every run processes things in the same
/// order. The dictionaries are only for fast lookup by id.
/// </summary>
public sealed class GameData
{
    public BalanceDef Balance { get; }
    public IReadOnlyList<StageDef> Stages { get; }
    public IReadOnlyList<BiomeDef> Biomes { get; }
    public IReadOnlyList<SpeciesDef> Species { get; }
    public IReadOnlyList<LivestockDef> Livestock { get; }
    public IReadOnlyList<BuildingDef> Buildings { get; }
    public IReadOnlyList<TrainingDef> Trainings { get; }
    public IReadOnlyList<GearDef> Gear { get; }
    public IReadOnlyList<FormationDef> Formations { get; }
    public IReadOnlyList<ShopItemDef> ShopItems { get; }
    public IReadOnlyList<TalentDef> Talents { get; }
    public IReadOnlyList<CommandDef> Commands { get; }
    public IReadOnlyList<ResourceDef> Resources { get; }
    public IReadOnlyList<EventDef> Events { get; }

    // C# vs Python: IReadOnlyDictionary is a dict you can read but not change.
    // The underlying Dictionary is private, so nothing outside can modify it.
    public IReadOnlyDictionary<string, SpeciesDef> SpeciesById { get; }
    public IReadOnlyDictionary<string, LivestockDef> LivestockById { get; }
    public IReadOnlyDictionary<string, BuildingDef> BuildingsById { get; }
    public IReadOnlyDictionary<string, TrainingDef> TrainingsById { get; }
    public IReadOnlyDictionary<string, GearDef> GearById { get; }
    public IReadOnlyDictionary<string, FormationDef> FormationsById { get; }
    public IReadOnlyDictionary<string, ShopItemDef> ShopItemsById { get; }
    public IReadOnlyDictionary<string, TalentDef> TalentsById { get; }
    public IReadOnlyDictionary<string, CommandDef> CommandsById { get; }
    public IReadOnlyDictionary<string, ResourceDef> ResourcesById { get; }

    private readonly Dictionary<CivStage, StageDef> _stages;
    private readonly Dictionary<Biome, BiomeDef> _biomes;

    public GameData(
        BalanceDef balance,
        IEnumerable<StageDef> stages,
        IEnumerable<BiomeDef> biomes,
        IEnumerable<SpeciesDef> species,
        IEnumerable<LivestockDef> livestock,
        IEnumerable<BuildingDef> buildings,
        IEnumerable<TrainingDef> trainings,
        IEnumerable<GearDef> gear,
        IEnumerable<FormationDef> formations,
        IEnumerable<ShopItemDef> shopItems,
        IEnumerable<TalentDef> talents,
        IEnumerable<CommandDef> commands,
        IEnumerable<ResourceDef> resources,
        IEnumerable<EventDef> events)
    {
        Balance = balance;
        Stages = stages.ToList();
        Biomes = biomes.ToList();
        Species = species.ToList();
        Livestock = livestock.ToList();
        Buildings = buildings.ToList();
        Trainings = trainings.ToList();
        Gear = gear.ToList();
        Formations = formations.ToList();
        ShopItems = shopItems.ToList();
        Talents = talents.ToList();
        Commands = commands.ToList();
        Resources = resources.ToList();
        Events = events.ToList();

        // ToDictionary is like {x.id: x for x in items}, except it throws on
        // duplicate keys. Validate() reports duplicates more readably first,
        // so these use a helper that keeps the first and skips repeats.
        SpeciesById = ById(Species, s => s.Id);
        LivestockById = ById(Livestock, l => l.Id);
        BuildingsById = ById(Buildings, b => b.Id);
        TrainingsById = ById(Trainings, t => t.Id);
        GearById = ById(Gear, g => g.Id);
        FormationsById = ById(Formations, f => f.Id);
        ShopItemsById = ById(ShopItems, i => i.Id);
        TalentsById = ById(Talents, t => t.Id);
        CommandsById = ById(Commands, c => c.Id);
        ResourcesById = ById(Resources, r => r.Id);
        _stages = ById(Stages, s => s.Stage);
        _biomes = ById(Biomes, b => b.Biome);
    }

    // C# vs Python: <T, TKey> are type parameters, like TypeVar in typing.
    // `where TKey : notnull` restricts what TKey can be.
    private static Dictionary<TKey, T> ById<T, TKey>(IEnumerable<T> items, Func<T, TKey> key) where TKey : notnull
    {
        var dict = new Dictionary<TKey, T>();
        foreach (T item in items)
            dict.TryAdd(key(item), item);
        return dict;
    }

    public StageDef Stage(CivStage stage) => _stages[stage];
    public BiomeDef Biome(Biome biome) => _biomes[biome];
    public bool HasStage(CivStage stage) => _stages.ContainsKey(stage);

    /// <summary>
    /// Checks the data for mistakes: duplicate ids, references to things that don't
    /// exist, impossible numbers. Returns a list of problems (empty = all good).
    /// </summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        BalanceDef b = Balance;

        // --- Duplicates ---
        CheckUnique(errors, "species", Species.Select(s => s.Id));
        CheckUnique(errors, "livestock", Livestock.Select(l => l.Id));
        CheckUnique(errors, "building", Buildings.Select(x => x.Id));
        CheckUnique(errors, "training", Trainings.Select(x => x.Id));
        CheckUnique(errors, "gear", Gear.Select(x => x.Id));
        CheckUnique(errors, "formation", Formations.Select(x => x.Id));
        CheckUnique(errors, "shop item", ShopItems.Select(x => x.Id));
        CheckUnique(errors, "talent", Talents.Select(x => x.Id));
        CheckUnique(errors, "command", Commands.Select(x => x.Id));
        CheckUnique(errors, "resource", Resources.Select(x => x.Id));
        CheckUnique(errors, "event", Events.Select(x => x.Id));
        CheckUnique(errors, "stage", Stages.Select(x => x.Stage.ToString()));
        CheckUnique(errors, "biome", Biomes.Select(x => x.Biome.ToString()));

        // --- Completeness: every stage and biome enum value needs a definition ---
        foreach (CivStage stage in Enum.GetValues<CivStage>())
            if (!_stages.ContainsKey(stage)) errors.Add($"stages.json: missing stage {stage}");
        foreach (Biome biome in Enum.GetValues<Biome>())
            if (!_biomes.ContainsKey(biome)) errors.Add($"biomes.json: missing biome {biome}");

        // --- Balance ---
        if (b.RealmAreaMinKm2 <= 0 || b.RealmAreaMaxKm2 < b.RealmAreaMinKm2) errors.Add("balance: bad realm area range");
        if (b.RegionCountMin < 2 || b.RegionCountMax < b.RegionCountMin) errors.Add("balance: bad region count range");
        if (b.StartingPopulationMin <= 0 || b.StartingPopulationMax < b.StartingPopulationMin) errors.Add("balance: bad starting population range");
        CheckCount(errors, "talentGradeWeights", b.TalentGradeWeights, 7);
        CheckCount(errors, "talentGradeBonusPct", b.TalentGradeBonusPct, 7);
        CheckCount(errors, "seasonRegrowthFactors", b.SeasonRegrowthFactors, 4);
        CheckCount(errors, "seasonBirthFactors", b.SeasonBirthFactors, 4);
        CheckCount(errors, "seasonFarmFactors", b.SeasonFarmFactors, 4);
        if (b.TierPowerMultipliers.Count == 0) errors.Add("balance: tierPowerMultipliers is empty");
        if (!b.SpeedOptions.Any(o => o.Multiplier == 1)) errors.Add("balance: speedOptions must include multiplier 1");
        if (b.SpeedOptions.Any(o => o.Multiplier < 1 || o.FaithShare < 0 || o.FaithShare >= 1)) errors.Add("balance: speed options need multiplier >= 1 and 0 <= faithShare < 1");
        if (b.SeasonRealMinutes <= 0) errors.Add("balance: seasonRealMinutes must be > 0");
        if (b.SpeedOptions.All(o => o.Multiplier != 1)) errors.Add("balance: speed options need x1");
        CombatDef combat = b.Combat;
        if (combat.Outcomes.Count == 0) errors.Add("balance: combat.outcomes is empty");
        if (combat.Outcomes.Count > 0 && combat.Outcomes.Min(o => o.MinRatio) > 0) errors.Add("balance: combat.outcomes needs a row with minRatio 0 (the worst result)");
        foreach (BattleOutcomeDef o in combat.Outcomes)
            if (new[] { o.AttackerLossPct, o.DefenderLossPct, o.LootPct, o.PopulationLossPct }.Any(p => p < 0 || p > 100) || o.BuildingLossChance is < 0 or > 1)
                errors.Add($"balance: combat outcome '{o.Name}' has a percentage outside 0-100 (or a chance outside 0-1)");
        if (combat.DiceSpread < 0 || combat.ReinforcementShare is < 0 or > 1 || combat.FallenWorldCoinShare is < 0 or > 1 || combat.ReportsKept < 1)
            errors.Add("balance: combat has a value out of range");

        // --- Species ---
        foreach (SpeciesDef s in Species)
        {
            if (s.Biomes.Count == 0) errors.Add($"species '{s.Id}': no biomes");
            if (s.FoodPerSeason <= 0) errors.Add($"species '{s.Id}': foodPerSeason must be > 0");
            if (s.Diet == Diet.Predator && s.Prey.Count == 0) errors.Add($"species '{s.Id}': predator with no prey");
            if (s.Diet == Diet.Grazer && s.Prey.Count > 0) errors.Add($"species '{s.Id}': grazer can't have prey");
            if (s.Huntable && s.MeatPerHead <= 0) errors.Add($"species '{s.Id}': huntable but meatPerHead is 0");
            foreach (string prey in s.Prey)
            {
                if (!SpeciesById.TryGetValue(prey, out SpeciesDef? preyDef)) errors.Add($"species '{s.Id}': unknown prey '{prey}'");
                else if (preyDef.MeatPerHead <= 0) errors.Add($"species '{s.Id}': prey '{prey}' needs meatPerHead > 0");
            }
        }

        // --- Livestock ---
        foreach (LivestockDef l in Livestock)
        {
            if (l.Biomes.Count == 0) errors.Add($"livestock '{l.Id}': no biomes");
            if (l.GrowthRatePerYear <= 0 || l.HeadsPerPerson <= 0) errors.Add($"livestock '{l.Id}': growth and headsPerPerson must be > 0");
            if (l.FodderPerSeason < 0 || l.MeatPerHeadPerSeason < 0) errors.Add($"livestock '{l.Id}': negative fodder or meat");
            if (l.ProductResourceId is not null && !ResourcesById.ContainsKey(l.ProductResourceId))
                errors.Add($"livestock '{l.Id}': unknown product resource '{l.ProductResourceId}'");
        }

        foreach (StageDef st in Stages)
            if (st.AscensionCost < 0) errors.Add($"stage {st.Stage}: negative ascensionCost");

        // --- Buildings ---
        foreach (BuildingDef bd in Buildings)
        {
            if (bd.Radius < 0) errors.Add($"building '{bd.Id}': negative radius");
            if (bd.OutputResourceId is not null)
            {
                if (!ResourcesById.ContainsKey(bd.OutputResourceId)) errors.Add($"building '{bd.Id}': unknown resource '{bd.OutputResourceId}'");
                if (bd.OutputAmount <= 0 || bd.OutputIntervalYears <= 0) errors.Add($"building '{bd.Id}': output needs amount and interval > 0");
            }
        }

        // --- Shop: each item must grant something of the right kind ---
        foreach (ShopItemDef item in ShopItems)
        {
            if (item.Price <= 0) errors.Add($"shop item '{item.Id}': price must be > 0");
            bool grantExists = item.Category switch
            {
                // C# vs Python: a `switch` expression is like `match` returning a value.
                ItemCategory.Building or ItemCategory.Plant => BuildingsById.ContainsKey(item.GrantsId),
                ItemCategory.Creature => SpeciesById.ContainsKey(item.GrantsId),
                ItemCategory.Livestock => LivestockById.ContainsKey(item.GrantsId),
                ItemCategory.Training => TrainingsById.ContainsKey(item.GrantsId),
                ItemCategory.Weapon => GearById.ContainsKey(item.GrantsId),
                _ => false,
            };
            if (!grantExists) errors.Add($"shop item '{item.Id}': {item.Category} '{item.GrantsId}' does not exist");
            if ((item.Category is ItemCategory.Creature or ItemCategory.Livestock) && item.Quantity <= 0)
                errors.Add($"shop item '{item.Id}': animal quantity must be > 0");
        }

        // --- Commands ---
        foreach (CommandDef c in Commands)
        {
            if (c.Cost < 0) errors.Add($"command '{c.Id}': negative cost");
            if (c.Action == CommandAction.Modifier && (c.DurationYears <= 0 || c.Effects.Count == 0))
                errors.Add($"command '{c.Id}': modifier commands need durationYears and effects");
            if (c.Action == CommandAction.ChooseRoad && c.Road is not (CivStage.Cultivation or CivStage.Martial or CivStage.Machine))
                errors.Add($"command '{c.Id}': road must be Cultivation, Martial or Machine");
        }

        if (!Talents.Any(t => !t.Hidden)) errors.Add("talents: need at least one non-hidden talent");
        foreach (TalentDef t in Talents)
            if (t.Effect is EffectType.StabilityPerSeason or EffectType.HuntingBan)
                errors.Add($"talent '{t.Id}': effect must be a percentage (…Pct) type");
        if (!FormationsById.ContainsKey("line")) errors.Add("formations: the default formation 'line' is missing");
        foreach (EventDef e in Events)
            if (e.ChancePerYear < 0 || e.ChancePerYear > 1) errors.Add($"event '{e.Id}': chancePerYear must be 0..1");

        return errors;
    }

    private static void CheckUnique(List<string> errors, string kind, IEnumerable<string> ids)
    {
        // GroupBy + Where is like collections.Counter, then keeping counts > 1.
        foreach (var dup in ids.GroupBy(id => id).Where(g => g.Count() > 1))
            errors.Add($"duplicate {kind} id '{dup.Key}'");
    }

    private static void CheckCount(List<string> errors, string name, List<double> values, int expected)
    {
        if (values.Count != expected) errors.Add($"balance: {name} needs {expected} values, has {values.Count}");
    }
}
