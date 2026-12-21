using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Engine;

/// <summary>Rolls random events each season: plagues, harvests, droughts, beasts, omens, fires.</summary>
public static class EventSystem
{
    public static void Run(TickContext ctx)
    {
        foreach (EventDef ev in ctx.Data.Events)
        {
            if (!ctx.Rng.Chance(ev.ChancePerYear / Realm.TicksPerYear)) continue;

            if (ev.Kind == EventKind.Drought)
            {
                Region region = ctx.Realm.Regions[ctx.Rng.NextInt(ctx.Realm.Regions.Count)];
                region.Vegetation *= 1 - ev.Magnitude;
                // Only worth a chronicle line if believers live there to notice.
                if (ctx.Realm.Settlements.Any(s => s.RegionId == region.Id))
                    ctx.Log(Format(ev.Message, null, region));
                continue;
            }

            if (ctx.Realm.Settlements.Count == 0) continue;
            Settlement s = ctx.Realm.Settlements[ctx.Rng.NextInt(ctx.Realm.Settlements.Count)];
            Modifiers mods = ctx.Mods[s.RegionId];
            string text = Format(ev.Message, s, ctx.Region(s.RegionId));

            switch (ev.Kind)
            {
                case EventKind.Plague:
                {
                    // Crowding drives plague: a sparse village barely suffers, a packed
                    // city suffers 1.5× the base. Healers and talents reduce it.
                    double resist = Math.Clamp(mods[EffectType.DiseaseResistancePct] / 100, 0, 1);
                    double crowdFactor = Math.Clamp(ctx.Crowding(s) * 2, 0.1, 1.5);
                    double share = Math.Min(0.5, ev.Magnitude * crowdFactor * (1 - resist));
                    double died = s.Population * share;
                    s.Population -= died;
                    ctx.Log($"{text} {died:N0} died.");
                    break;
                }
                case EventKind.BeastAttack:
                {
                    // Walls and palisades protect: +25% defense = 1/1.25 of the losses.
                    double died = s.Population * ev.Magnitude / mods.Multiplier(EffectType.DefensePct);
                    s.Population -= died;
                    ctx.Log($"{text} {died:N0} were killed.");
                    break;
                }
                case EventKind.Harvest:
                {
                    long food = (long)(s.Population * ctx.Balance.FoodPerPersonPerSeason * Realm.TicksPerYear * ev.Magnitude);
                    s.FoodStock += food;
                    ctx.Log($"{text} +{food:N0} food.");
                    break;
                }
                case EventKind.Blessing:
                    s.Stability = Math.Min(1, s.Stability + ev.Magnitude);
                    ctx.Log(text);
                    break;
                case EventKind.Fire:
                    s.FoodStock = (long)(s.FoodStock * (1 - ev.Magnitude));
                    ctx.Log(text);
                    break;
            }
        }
    }

    private static string Format(string message, Settlement? s, Region region) =>
        message.Replace("{settlement}", s?.Name ?? "").Replace("{region}", region.Name);
}
