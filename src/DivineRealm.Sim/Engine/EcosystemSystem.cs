using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>
/// Plants, grazers and predators, region by region, one season at a time.
/// A simple discrete Lotka–Volterra-style model:
///   1. Vegetation regrows logistically toward the region's capacity (none in winter).
///   2. Grazers eat vegetation. If there isn't enough, fewer are born and some starve (overgrazing).
///   3. Predators eat a capped share of their prey. Same rule: hungry predators breed less and starve.
/// </summary>
public static class EcosystemSystem
{
    public static void Run(TickContext ctx)
    {
        foreach (Region region in ctx.Realm.Regions)
            RunRegion(ctx, region);
    }

    private static void RunRegion(TickContext ctx, Region region)
    {
        BalanceDef bal = ctx.Balance;
        Modifiers mods = ctx.Mods[region.Id];
        IReadOnlyList<SpeciesPopulation> pops = ctx.SpeciesIn(region.Id);

        // ---- 1. Vegetation regrowth ----
        double capacity = VegetationCapacity(ctx, region);
        double rate = bal.VegetationRegrowthPerSeason * bal.SeasonRegrowthFactors[ctx.SeasonIndex]
                      * mods.Multiplier(EffectType.VegetationRegrowthPct);
        double veg = Math.Max(region.Vegetation, capacity * bal.VegetationSeedBank);
        veg += rate * veg * (1 - veg / capacity);
        veg = Math.Min(veg, capacity);

        // ---- 2. Grazers eat ----
        // Only part of the standing vegetation can be reached in a season (the rest is
        // too high, too far, or too tough), so plants are never grazed to zero.
        // Each grazer species gets an equal share of what's reachable: different
        // animals eat different plants, so they don't all compete for the same food.
        int grazerSpecies = 0;
        foreach (SpeciesPopulation pop in pops)
            if (pop.Count > 0 && ctx.Data.SpeciesById[pop.SpeciesId].Diet == Diet.Grazer) grazerSpecies++;

        if (grazerSpecies > 0)
        {
            double sharePerSpecies = veg * bal.MaxGrazingFraction / grazerSpecies;
            double totalEaten = 0;
            foreach (SpeciesPopulation pop in pops)
            {
                SpeciesDef def = ctx.Data.SpeciesById[pop.SpeciesId];
                if (def.Diet != Diet.Grazer || pop.Count <= 0) continue;

                double wanted = pop.Count * def.FoodPerSeason;
                double eaten = Math.Min(wanted, sharePerSpecies);
                totalEaten += eaten;
                GrowOrShrink(ctx, pop, def, fed: eaten / wanted);
            }
            veg -= totalEaten;
        }
        region.Vegetation = Math.Max(0, veg);

        // ---- 3. Predators hunt ----
        // Each prey population can lose at most MaxPredationFraction per season: the
        // rest hide, flee, or live where predators can't reach. That catchable part is
        // split evenly between the predator species that hunt it (like grazers' shares),
        // so a numerous predator can't starve out a rarer one, and list order doesn't matter.
        var predators = pops.Where(p => p.Count > 0 && ctx.Data.SpeciesById[p.SpeciesId].Diet == Diet.Predator).ToList();

        // How many predator species hunt each prey here. The dictionary is keyed by the
        // population object itself.
        var hunters = new Dictionary<SpeciesPopulation, int>();
        foreach (SpeciesPopulation prey in pops)
            hunters[prey] = predators.Count(p => ctx.Data.SpeciesById[p.SpeciesId].Prey.Contains(prey.SpeciesId));

        // Work out everyone's catch first, then apply it, so all predators see the same prey counts.
        var losses = new Dictionary<SpeciesPopulation, double>();
        foreach (SpeciesPopulation predator in predators)
        {
            SpeciesDef def = ctx.Data.SpeciesById[predator.SpeciesId];

            // Appetite is measured in meat, so a wolf needs many rabbits but few deer.
            double wanted = predator.Count * def.FoodPerSeason;
            double available = 0;
            foreach (SpeciesPopulation prey in pops)
                if (def.Prey.Contains(prey.SpeciesId))
                    available += CatchableHeads(prey, hunters, bal) * ctx.Data.SpeciesById[prey.SpeciesId].MeatPerHead;

            double eaten = Math.Min(wanted, available);
            if (eaten > 0)
            {
                // Every prey species gives up the same fraction of this predator's share of it.
                double fraction = eaten / available;
                foreach (SpeciesPopulation prey in pops)
                    if (def.Prey.Contains(prey.SpeciesId))
                        losses[prey] = losses.GetValueOrDefault(prey) + CatchableHeads(prey, hunters, bal) * fraction;
            }

            GrowOrShrink(ctx, predator, def, fed: wanted > 0 ? eaten / wanted : 1.0);
        }

        foreach (SpeciesPopulation prey in pops)
            if (losses.TryGetValue(prey, out double heads))
                prey.Count = Math.Max(0, prey.Count - heads);
    }

    /// <summary>Heads of this prey one predator species can catch this season (its even share).</summary>
    private static double CatchableHeads(SpeciesPopulation prey, Dictionary<SpeciesPopulation, int> hunters, BalanceDef bal) =>
        hunters[prey] > 0 ? prey.Count * bal.MaxPredationFraction / hunters[prey] : 0;

    /// <summary>Applies one season of births and deaths. <paramref name="fed"/> is 0..1: how well it ate.</summary>
    private static void GrowOrShrink(TickContext ctx, SpeciesPopulation pop, SpeciesDef def, double fed)
    {
        BalanceDef bal = ctx.Balance;
        double births = def.BirthRatePerYear * bal.SeasonBirthFactors[ctx.SeasonIndex] / Realm.TicksPerYear * fed;
        double deaths = def.DeathRatePerYear / Realm.TicksPerYear + (1 - fed) * bal.AnimalStarvationPerSeason;
        pop.Count = Math.Max(0, pop.Count * (1 + births - deaths));
    }

    /// <summary>Maximum vegetation the region can hold, including bonuses.</summary>
    public static double VegetationCapacity(TickContext ctx, Region region) =>
        ctx.Data.Biome(region.Biome).VegetationPerKm2 * region.AreaKm2
        * ctx.Mods[region.Id].Multiplier(EffectType.VegetationCapacityPct);

    /// <summary>
    /// Removes populations that fell below the extinction threshold, and chronicles it.
    /// Runs after hunting, so it catches species wiped out by believers too.
    /// </summary>
    public static void CheckExtinctions(TickContext ctx)
    {
        foreach (SpeciesPopulation pop in ctx.Realm.Species)
        {
            if (pop.Count > 0 && pop.Count < ctx.Balance.ExtinctionThreshold)
            {
                pop.Count = 0;
                string species = ctx.Data.SpeciesById[pop.SpeciesId].Name;
                ctx.Log($"The last {species} of {ctx.Region(pop.RegionId).Name} died out.");
            }
        }
    }
}
