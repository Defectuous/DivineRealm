using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>Buildings with a timer produce resources into the god's inventory.</summary>
public static class ProductionSystem
{
    public static void Run(TickContext ctx)
    {
        foreach (PlacedBuilding building in ctx.Realm.Buildings)
        {
            if (!ctx.Data.BuildingsById.TryGetValue(building.BuildingId, out BuildingDef? def)) continue;
            if (def.OutputResourceId is null || ctx.Realm.Tick < building.NextOutputTick) continue;

            ctx.Realm.Inventory.AddResource(def.OutputResourceId, def.OutputAmount);
            building.NextOutputTick += IntervalTicks(def);

            // Only chronicle rare outputs, so yearly honey doesn't flood the log.
            if (def.OutputIntervalYears >= 5)
            {
                string resource = ctx.Data.ResourcesById[def.OutputResourceId].Name;
                ctx.Log($"The {def.Name} in {ctx.Region(building.RegionId).Name} produced {def.OutputAmount} {resource}.");
            }
        }
    }

    /// <summary>A building's production interval in ticks (at least 1).</summary>
    public static long IntervalTicks(BuildingDef def) =>
        Math.Max(1, (long)Math.Round(def.OutputIntervalYears * Realm.TicksPerYear));
}
