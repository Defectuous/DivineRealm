using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>
/// One season of life in each settlement:
/// farm and hunt → eat (or starve) → births and deaths → knowledge → stability → train soldiers.
/// </summary>
public static class SettlementSystem
{
    public static void Run(TickContext ctx)
    {
        // ToList() copies the list, so the loop is safe even if something changes the original.
        foreach (Settlement s in ctx.Realm.Settlements.ToList())
            RunSettlement(ctx, s);
    }

    private static void RunSettlement(TickContext ctx, Settlement s)
    {
        BalanceDef bal = ctx.Balance;
        Region region = ctx.Region(s.RegionId);
        BiomeDef biome = ctx.Data.Biome(region.Biome);
        StageDef stage = ctx.Data.Stage(s.Stage);
        Modifiers mods = ctx.Mods[region.Id];

        ArmyUnit? unit = UnitOf(ctx.Realm, s);
        TrainingDef? training = s.TrainingId is null ? null : ctx.Data.TrainingsById.GetValueOrDefault(s.TrainingId);

        double people = s.Population + (unit?.Count ?? 0); // soldiers eat from their home settlement
        double need = people * bal.FoodPerPersonPerSeason;
        double crowding = ctx.Crowding(s);

        // ---- Food production ----
        // Overcrowded land yields less per person: everyone shares the same fields.
        double crowdFactor = crowding <= 1 ? 1 : 1 / crowding;
        double crops = s.Population * stage.Productivity * biome.FarmYield
                       * bal.SeasonFarmFactors[ctx.SeasonIndex]
                       * mods.Multiplier(EffectType.FoodProductionPct) * crowdFactor;

        // Meat comes from the settlement's own herds first; hunters only make up the rest.
        // A civilization with enough livestock barely touches the wild animals.
        double herdMeat = TendHerds(ctx, s);
        double meatWanted = need * bal.MeatShareOfDiet * (training?.MeatDemandMultiplier ?? 1);
        double huntWanted = Math.Max(0, meatWanted - herdMeat);
        double hunted = mods[EffectType.HuntingBan] > 0 ? 0 : Hunt(ctx, region, huntWanted);
        double produced = crops + herdMeat + hunted;

        // ---- Eating ----
        double stock = s.FoodStock + produced - need;
        bool famine = false;
        if (stock < 0)
        {
            double shortfall = Math.Min(1, -stock / need); // 0..1: share of the need that went uneaten
            double died = s.Population * shortfall * bal.FamineDeathRate;
            s.Population -= died;
            s.Stability -= shortfall * bal.FamineStabilityLoss;
            stock = 0;
            famine = true;
            if (died >= Math.Max(1, s.Population * 0.02))
                ctx.Log($"Famine struck {s.Name}: {died:N0} starved.");
        }
        else
        {
            double spoilage = bal.FoodSpoilagePerSeason * Math.Max(0, 1 - mods[EffectType.SpoilageReductionPct] / 100);
            stock -= stock * spoilage;
        }
        s.FoodStock = (long)Math.Floor(stock);

        // ---- Births and deaths ----
        // Plenty of food (up to 1.5× the need) means more children; scarcity means fewer.
        double abundance = need > 0 ? Math.Min(1.5, produced / need) : 1;
        double births = famine ? 0
            : s.Population * stage.BirthRatePerYear / Realm.TicksPerYear
              * mods.Multiplier(EffectType.BirthRatePct) * abundance * (0.5 + 0.5 * s.Stability);

        double deaths = s.Population * stage.DeathRatePerYear / Realm.TicksPerYear;

        double diseaseResist = Math.Clamp(mods[EffectType.DiseaseResistancePct] / 100, 0, 1);
        double disease = crowding > bal.DiseaseCrowdingThreshold
            ? s.Population * (crowding - bal.DiseaseCrowdingThreshold) * bal.DiseaseRatePerCrowding * (1 - diseaseResist)
            : 0;

        double predatorShare = 0;
        foreach (SpeciesPopulation pop in ctx.SpeciesIn(region.Id))
        {
            SpeciesDef def = ctx.Data.SpeciesById[pop.SpeciesId];
            if (def.DangerPerSeason > 0)
                predatorShare += def.DangerPerSeason * pop.Count / region.AreaKm2;
        }
        double killed = s.Population * Math.Min(0.02, predatorShare);

        s.Population = Math.Max(0, s.Population + births - deaths - disease - killed);

        // ---- Knowledge ----
        s.Knowledge += s.Population * stage.KnowledgePerCapitaPerSeason * mods.Multiplier(EffectType.KnowledgePct);

        // ---- Stability ----
        // Drifts toward a target each season; overcrowding lowers the target.
        double target = 1 - Math.Max(0, crowding - 0.9) * bal.CrowdingStabilityPenalty;
        s.Stability += (target - s.Stability) * bal.StabilityRecoveryRate + mods[EffectType.StabilityPerSeason];
        s.Stability = Math.Clamp(s.Stability, 0, 1);

        // ---- Soldiers ----
        if (training is not null)
            Recruit(ctx, s, training, mods);
        if (unit is not null && unit.Count > 0)
            SoldierDeaths(ctx, unit);
    }

    /// <summary>
    /// Collects meat from the settlement's herds (a sustainable share that doesn't
    /// shrink them) and adds herd products such as wool to the god's inventory.
    /// </summary>
    private static double TendHerds(TickContext ctx, Settlement s)
    {
        double meat = 0;
        foreach (Herd herd in ctx.HerdsIn(s.RegionId))
        {
            if (herd.SettlementId != s.Id || herd.Count <= 0) continue;
            LivestockDef def = ctx.Data.LivestockById[herd.LivestockId];
            meat += herd.Count * def.MeatPerHeadPerSeason;

            if (def.ProductResourceId is null) continue;
            herd.ProductProgress += herd.Count * def.ProductPerHeadPerYear / Realm.TicksPerYear;
            long whole = (long)Math.Floor(herd.ProductProgress);
            if (whole > 0)
            {
                ctx.Realm.Inventory.AddResource(def.ProductResourceId, whole);
                herd.ProductProgress -= whole;
            }
        }
        return meat;
    }

    /// <summary>
    /// Believers hunt huntable species in their region for meat. They take at most
    /// MaxHuntFraction of each population per season. Returns the meat gained.
    /// </summary>
    private static double Hunt(TickContext ctx, Region region, double meatWanted)
    {
        if (meatWanted <= 0) return 0;

        double meatAvailable = 0;
        foreach (SpeciesPopulation pop in ctx.SpeciesIn(region.Id))
        {
            SpeciesDef def = ctx.Data.SpeciesById[pop.SpeciesId];
            if (def.Huntable) meatAvailable += pop.Count * ctx.Balance.MaxHuntFraction * def.MeatPerHead;
        }
        if (meatAvailable <= 0) return 0;

        double meatTaken = Math.Min(meatWanted, meatAvailable);
        double fraction = meatTaken / meatAvailable; // the same share of every huntable species
        foreach (SpeciesPopulation pop in ctx.SpeciesIn(region.Id))
        {
            SpeciesDef def = ctx.Data.SpeciesById[pop.SpeciesId];
            if (def.Huntable) pop.Count -= pop.Count * ctx.Balance.MaxHuntFraction * fraction;
        }
        return meatTaken;
    }

    private static void Recruit(TickContext ctx, Settlement s, TrainingDef training, Modifiers mods)
    {
        // A settlement can't spare more than a share of its people for war.
        if ((UnitOf(ctx.Realm, s)?.Count ?? 0) >= s.Population * ctx.Balance.MaxSoldierShare) return;

        double rate = training.RecruitRatePerYear / Realm.TicksPerYear * mods.Multiplier(EffectType.RecruitRatePct);
        s.RecruitProgress += s.Population * rate;
        int recruits = (int)Math.Floor(s.RecruitProgress);
        if (recruits <= 0) return;

        s.RecruitProgress -= recruits;
        s.Population -= recruits;

        ArmyUnit unit = UnitOf(ctx.Realm, s) ?? CreateUnit(ctx.Realm, s);
        unit.Count += recruits;
        unit.Tier = training.Tier; // the whole unit trains to the method's tier
        unit.RegionId = s.RegionId;
    }

    /// <summary>
    /// Soldiers die of old age and accidents. Expected deaths are usually a fraction,
    /// so we round randomly: 0.3 expected deaths → 30% chance of one death. Over time
    /// the average is exactly right, and counts stay whole numbers.
    /// </summary>
    private static void SoldierDeaths(TickContext ctx, ArmyUnit unit)
    {
        double expected = unit.Count * ctx.Balance.SoldierDeathRatePerYear / Realm.TicksPerYear;
        int deaths = (int)Math.Floor(expected + ctx.Rng.NextDouble());
        unit.Count = Math.Max(0, unit.Count - deaths);
    }

    public static ArmyUnit? UnitOf(Realm realm, Settlement s) =>
        realm.Army.FirstOrDefault(u => u.HomeSettlementId == s.Id);

    private static ArmyUnit CreateUnit(Realm realm, Settlement s)
    {
        var unit = new ArmyUnit
        {
            Id = realm.NewId("u"),
            Name = $"{s.Name} Warriors",
            RegionId = s.RegionId,
            Count = 0,
            HomeSettlementId = s.Id,
        };
        realm.Army.Add(unit);
        return unit;
    }
}
