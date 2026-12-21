using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>
/// Settlement life events that change the map: abandonment, advancing a stage,
/// civil conflict (and rebels splitting off), and founding new towns when crowded.
/// </summary>
public static class ExpansionSystem
{
    public static void Run(TickContext ctx)
    {
        RemoveAbandoned(ctx);

        foreach (Settlement s in ctx.Realm.Settlements.ToList())
        {
            AnnounceReadiness(ctx, s);
            CivilConflict(ctx, s);
            NaturalFounding(ctx, s);
        }
    }

    private static void RemoveAbandoned(TickContext ctx)
    {
        foreach (Settlement s in ctx.Realm.Settlements.Where(s => s.Population < 1).ToList())
        {
            ctx.Realm.Settlements.Remove(s);
            ctx.Realm.Herds.RemoveAll(h => h.SettlementId == s.Id); // untended animals scatter
            foreach (ArmyUnit unit in ctx.Realm.Army.Where(u => u.HomeSettlementId == s.Id))
                unit.HomeSettlementId = null;
            ctx.Log($"{s.Name} has been abandoned.");
        }
    }

    /// <summary>The stage a settlement would advance into next, or null if none.</summary>
    public static CivStage? NextStage(Realm realm, Settlement s) => s.Stage switch
    {
        < CivStage.Tier10 => s.Stage + 1,   // enums support + like ints
        CivStage.Tier10 => realm.ChosenRoad, // null until the god chooses a road
        _ => null,                           // already on a Growth Road
    };

    /// <summary>Lists which requirements for the next stage are still unmet (empty = ready).</summary>
    public static List<string> MissingRequirements(Realm realm, GameData data, Settlement s)
    {
        var missing = new List<string>();
        CivStage? next = NextStage(realm, s);
        if (next is null)
        {
            missing.Add(s.Stage == CivStage.Tier10 ? "the god must choose a Growth Road" : "final stage reached");
            return missing;
        }

        StageDef req = data.Stage(next.Value);
        double soldiers = realm.Army.Where(u => u.HomeSettlementId == s.Id).Sum(u => u.Count);
        double need = (s.Population + soldiers) * data.Balance.FoodPerPersonPerSeason;

        if (s.Population < req.MinPopulation) missing.Add($"population {s.Population:N0}/{req.MinPopulation:N0}");
        if (s.Knowledge < req.MinKnowledge) missing.Add($"knowledge {s.Knowledge:N0}/{req.MinKnowledge:N0}");
        if (s.Stability < req.MinStability) missing.Add($"stability {s.Stability:P0}/{req.MinStability:P0}");
        if (s.FoodStock < req.MinFoodStockSeasons * need) missing.Add($"food stock {s.FoodStock:N0}/{req.MinFoodStockSeasons * need:N0}");
        if (realm.Settlements.Count < req.MinSettlementsInRealm) missing.Add($"settlements in realm {realm.Settlements.Count}/{req.MinSettlementsInRealm}");
        return missing;
    }

    /// <summary>
    /// Settlements never change stage on their own: when one meets every requirement,
    /// the chronicle announces it (once) and it waits for the god's blessing.
    /// </summary>
    private static void AnnounceReadiness(TickContext ctx, Settlement s)
    {
        if (s.AscensionAnnounced) return;
        CivStage? next = NextStage(ctx.Realm, s);
        if (next is null || MissingRequirements(ctx.Realm, ctx.Data, s).Count > 0) return;

        s.AscensionAnnounced = true;
        StageDef stage = ctx.Data.Stage(next.Value);
        ctx.Log($"{s.Name} is ready to enter the {stage.Name} age and awaits your blessing (ascend {s.Id}, {RealmStats.BlessingCostText(ctx.Realm, ctx.Data, s, next.Value)}).");
    }

    /// <summary>Moves a settlement into its next stage. Called by the god's ascend action.</summary>
    public static void Advance(TickContext ctx, Settlement s, CivStage next)
    {
        s.Stage = next;
        s.AscensionAnnounced = false;
        ctx.Log($"By your blessing, {s.Name} has entered the {ctx.Data.Stage(next).Name} age!");
    }

    private static void CivilConflict(TickContext ctx, Settlement s)
    {
        BalanceDef bal = ctx.Balance;
        if (s.Stability >= bal.CivilConflictStability || !ctx.Rng.Chance(bal.CivilConflictChancePerSeason)) return;

        double died = s.Population * bal.CivilConflictDeathRate;
        s.Population -= died;
        s.Stability = 0.5; // the fighting burns out the anger, for now

        Region? refuge = s.Population >= bal.MinPopulationToFound ? LeastCrowdedNeighbor(ctx, s) : null;
        if (refuge is not null)
        {
            Settlement rebels = FoundSettlement(ctx, s, refuge, bal.FoundingPopulationShare);
            ctx.Log($"Civil war in {s.Name}: {died:N0} died, and rebels left to found {rebels.Name} in {refuge.Name}.");
        }
        else
        {
            ctx.Log($"Civil unrest in {s.Name}: {died:N0} died in the fighting.");
        }
    }

    private static void NaturalFounding(TickContext ctx, Settlement s)
    {
        BalanceDef bal = ctx.Balance;
        if (s.Population < bal.MinPopulationToFound || ctx.Crowding(s) < bal.FoundingCrowding) return;
        if (!ctx.Rng.Chance(bal.FoundingChancePerSeason)) return;

        Region? target = LeastCrowdedNeighbor(ctx, s);
        if (target is null) return;

        Settlement founded = FoundSettlement(ctx, s, target, bal.FoundingPopulationShare);
        ctx.Log($"Settlers from {s.Name} founded {founded.Name} in {target.Name}.");
    }

    /// <summary>The neighbouring region with the most free housing, if it's less than 30% full.</summary>
    private static Region? LeastCrowdedNeighbor(TickContext ctx, Settlement s)
    {
        Region? best = null;
        double bestCrowding = 0.3; // only consider regions with plenty of room
        foreach (string id in ctx.Region(s.RegionId).NeighborIds)
        {
            Region region = ctx.Region(id);
            double housing = ctx.Housing(region, s.Stage);
            if (housing <= 0) continue;
            double crowding = ctx.RegionPopulation(id) / housing;
            if (crowding < bestCrowding)
            {
                best = region;
                bestCrowding = crowding;
            }
        }
        return best;
    }

    /// <summary>
    /// Moves <paramref name="share"/> of a settlement's people and food into a new settlement.
    /// Used by natural founding, civil war rebels, and the "found a new city" command.
    /// </summary>
    public static Settlement FoundSettlement(TickContext ctx, Settlement source, Region target, double share)
    {
        double movers = source.Population * share;
        long food = (long)(source.FoodStock * share);

        var settlement = new Settlement
        {
            Id = ctx.Realm.NewId("s"),
            Name = NameGenerator.SettlementName(ctx.Rng),
            RegionId = target.Id,
            Population = movers,
            Stage = source.Stage,
            FoodStock = food,
            Stability = 0.8,
            Knowledge = source.Knowledge * 0.5, // settlers bring some of what they know
        };

        source.Population -= movers;
        source.FoodStock -= food;
        ctx.Realm.Settlements.Add(settlement);

        // Settlers drive part of each herd along, if the animals can live in the new land.
        foreach (Herd herd in ctx.Realm.Herds.Where(h => h.SettlementId == source.Id).ToList())
        {
            if (!ctx.Data.LivestockById[herd.LivestockId].Biomes.Contains(target.Biome)) continue;
            double moved = herd.Count * share;
            herd.Count -= moved;
            ctx.Realm.Herds.Add(new Herd { LivestockId = herd.LivestockId, SettlementId = settlement.Id, Count = moved });
        }
        return settlement;
    }
}
