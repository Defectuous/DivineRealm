using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>
/// Adds up every active effect (talents, buildings in range, divine commands)
/// into one <see cref="Modifiers"/> per region.
/// </summary>
public static class ModifierCalculator
{
    public static Dictionary<string, Modifiers> Compute(Realm realm, GameData data)
    {
        var mods = realm.Regions.ToDictionary(r => r.Id, _ => new Modifiers());

        // Talents apply realm-wide. Their size depends on the grade.
        foreach (RealmTalent? talent in new[] { realm.Talent, realm.HiddenTalent })
        {
            if (talent is null || !data.TalentsById.TryGetValue(talent.TalentId, out TalentDef? def)) continue;
            double bonus = data.Balance.TalentGradeBonusPct[(int)talent.Grade];
            foreach (Modifiers m in mods.Values)
                m.Add(def.Effect, bonus);
        }

        // Geography: rivers, coast, hills and mountains give their region bonuses.
        foreach (Region region in realm.Regions)
            foreach ((TerrainEffectDef effect, double amount) in TerrainBonuses(region, data.Balance))
                mods[region.Id].Add(effect.Effect, amount);

        // Buildings affect their own region and every region within their radius.
        // Copies of the same building don't stack: a region gets each building's
        // effects at most once (two shrines nearby still give +10%, not +20%).
        // Different buildings do combine (shrine + temple = +35%).
        var applied = new HashSet<(string RegionId, string BuildingId)>(); // a tuple, like Python's (a, b)
        foreach (PlacedBuilding building in realm.Buildings)
        {
            if (!data.BuildingsById.TryGetValue(building.BuildingId, out BuildingDef? def)) continue;
            foreach (string regionId in RegionsWithin(realm, building.RegionId, def.Radius))
            {
                if (!applied.Add((regionId, def.Id))) continue; // already counted here
                foreach (EffectDef effect in def.Effects)
                    mods[regionId].Add(effect);
            }
        }

        // Active divine commands affect their target region.
        foreach (ActiveCommand command in realm.ActiveCommands)
        {
            if (!data.CommandsById.TryGetValue(command.CommandId, out CommandDef? def)) continue;
            if (!mods.TryGetValue(command.RegionId, out Modifiers? m)) continue;
            foreach (EffectDef effect in def.Effects)
                m.Add(effect);
        }

        return mods;
    }

    /// <summary>
    /// The terrain bonuses a region gets (only those above zero), for the simulation and
    /// for showing in the UI.
    /// </summary>
    // C# vs Python: `yield return` makes this a generator, exactly like `yield` in Python.
    public static IEnumerable<(TerrainEffectDef Effect, double Amount)> TerrainBonuses(Region region, BalanceDef bal)
    {
        if (region.Features is null) yield break;
        foreach (TerrainEffectDef effect in bal.TerrainEffects)
        {
            double amount = effect.AmountFor(region.Features);
            if (amount > 0) yield return (effect, amount);
        }
    }

    /// <summary>
    /// Region ids within <paramref name="radius"/> steps of <paramref name="startId"/>
    /// in the region graph (breadth-first search). Radius 0 = just the start region.
    /// </summary>
    public static List<string> RegionsWithin(Realm realm, string startId, int radius)
    {
        var found = new List<string> { startId };
        var seen = new HashSet<string> { startId }; // HashSet = Python set
        var frontier = new List<string> { startId };

        for (int step = 0; step < radius; step++)
        {
            var next = new List<string>();
            foreach (string id in frontier)
            {
                Region? region = realm.FindRegion(id);
                if (region is null) continue;
                foreach (string neighbor in region.NeighborIds)
                    if (seen.Add(neighbor)) // Add returns false if already present
                    {
                        found.Add(neighbor);
                        next.Add(neighbor);
                    }
            }
            frontier = next;
        }
        return found;
    }
}
