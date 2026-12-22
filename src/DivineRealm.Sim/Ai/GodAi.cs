using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Ai;

/// <summary>
/// A computer god that plays a realm with exactly the actions a player has (GodActions):
/// it blesses ready settlements, sells resources, builds a standard set of buildings in
/// every settled region, keeps livestock, founds cities when an age needs more of them,
/// and (if <paramref name="militaryShare"/> &gt; 0) trains and arms soldiers. Call
/// <see cref="Act"/> once per realm year.
///
/// Used by NPC gods and by the BalanceRunner's scripted strategy.
/// </summary>
/// <param name="militaryShare">0..1: the share of its coins it may spend on war each year
/// (training, weapons), and the share of its settlements it trains soldiers in.</param>
// C# vs Python: a "primary constructor" (the parameter list after the class name) is like
// an __init__ whose parameters every method can use.
public sealed class GodAi(double militaryShare = 0)
{
    // Buildings to have in every region with believers, in priority order.
    private static readonly string[] PerRegion =
    [
        "berry_thicket", "shrine", "granary", "healer_hut", "school", "wheat_field", "temple", "library",
        "orchard", "aqueduct", "observatory", "grand_cathedral", "university", "celestial_spire", "world_tree",
        "sky_gardens", "hall_of_ancestors", "grand_archive", "divine_throne",
    ];

    // Livestock cards, best first; the first one a settlement can keep is used.
    private static readonly string[] LivestockCards = ["cattle_herd", "pig_sty", "sheep_flock", "goat_herd"];

    public double MilitaryShare => militaryShare;

    // Coins kept back this year for a blessing that only lacks coins (see Act).
    private long _reserve;

    public void Act(Realm realm, GameData data)
    {
        // 0. Bless every settlement that is ready to advance (biggest first: most faith gained).
        foreach (Settlement s in realm.Settlements.OrderByDescending(s => s.Population).ThenBy(s => s.Id, StringComparer.Ordinal).ToList())
            GodActions.Ascend(realm, data, s.Id);

        // 0b. Save up: if a settlement lacks nothing but the price of its blessing, keep that
        // much back instead of spending it on cards. Without this the god buys herds and
        // buildings every year and never affords the next age.
        _reserve = 0;
        foreach (Settlement s in realm.Settlements)
        {
            CivStage? next = ExpansionSystem.NextStage(realm, s);
            if (next is null || ExpansionSystem.MissingRequirements(realm, data, s).Count > 0) continue;
            long cost = RealmStats.BlessingCost(realm, data, s, next.Value);
            if (_reserve == 0 || cost < _reserve) _reserve = cost; // the cheapest one first
        }

        // 0c. Calm a settlement whose only problem is unrest, and choose a Growth Road at Tier 10.
        foreach (Settlement s in realm.Settlements.OrderByDescending(s => s.Population).ThenBy(s => s.Id, StringComparer.Ordinal).Take(3).ToList())
        {
            List<string> missing = ExpansionSystem.MissingRequirements(realm, data, s);
            if (missing.Count > 0 && missing.All(m => m.StartsWith("stability"))
                && !realm.ActiveCommands.Any(c => c.CommandId == "calm_the_people" && c.TargetId == s.Id))
                Spend(realm, data.CommandsById["calm_the_people"].Cost, () => GodActions.IssueCommand(realm, data, "calm_the_people", s.Id));
        }
        if (realm.ChosenRoad is null && realm.HighestStage == CivStage.Tier10)
        {
            string[] roads = ["road_cultivation", "road_martial", "road_machine"];
            string road = roads[(int)(realm.Seed % (ulong)roads.Length)]; // each god has its own leaning
            Spend(realm, data.CommandsById[road].Cost, () => GodActions.IssueCommand(realm, data, road, null));
        }

        // 1. Sell everything buildings and herds produced.
        foreach ((string id, long amount) in realm.Inventory.Resources.OrderBy(r => r.Key, StringComparer.Ordinal).ToList())
            GodActions.Sell(realm, data, id, amount);

        // 2. Soldiers first, within the war budget (a warlike god arms before it builds).
        if (militaryShare > 0) Arm(realm, data);

        // 3. Build up each settled region.
        List<string> settled = realm.Settlements.Select(s => s.RegionId).Distinct().ToList();
        foreach (string regionId in settled)
            foreach (string itemId in PerRegion)
            {
                string buildingId = data.ShopItemsById[itemId].GrantsId;
                if (!realm.Buildings.Any(b => b.RegionId == regionId && b.BuildingId == buildingId))
                    BuyAndPlace(realm, data, itemId, regionId);
            }

        // 3b. Keep each settlement's herds at least half full, so believers hunt less.
        foreach (Settlement s in realm.Settlements.ToList())
            foreach (string card in LivestockCards)
            {
                LivestockDef def = data.LivestockById[data.ShopItemsById[card].GrantsId];
                Biome biome = realm.FindRegion(s.RegionId)!.Biome;
                if (!def.Biomes.Contains(biome) || s.Stage < def.MinStage) continue;
                double herd = realm.Herds.Where(h => h.SettlementId == s.Id && h.LivestockId == def.Id).Sum(h => h.Count);
                if (herd < s.Population * def.HeadsPerPerson * 0.5)
                    BuyAndPlace(realm, data, card, s.Id);
                break;
            }

        // 4. One Moon Pool, for the dew.
        if (settled.Count > 0 && !realm.Buildings.Any(b => b.BuildingId == "moon_pool"))
            BuyAndPlace(realm, data, "moon_pool", settled[0]);

        // 5. Found a city when the next stage needs more settlements.
        Settlement? biggest = realm.Settlements.MaxBy(s => s.Population);
        if (biggest is null) return;
        bool needsSettlements = ExpansionSystem.MissingRequirements(realm, data, biggest)
            .Any(m => m.StartsWith("settlements in realm"));
        if (needsSettlements)
        {
            Region home = realm.FindRegion(biggest.RegionId)!;
            string? empty = home.NeighborIds.FirstOrDefault(id => realm.Settlements.All(s => s.RegionId != id));
            if (empty is not null)
                GodActions.IssueCommand(realm, data, "found_city", empty);
        }
    }

    /// <summary>
    /// Trains soldiers in the biggest settlements, gives every unit the best weapon it can
    /// afford, and picks the strongest formation unlocked. Spends at most militaryShare of
    /// its coins on each purchase.
    /// </summary>
    private void Arm(Realm realm, GameData data)
    {
        CivStage stage = realm.HighestStage;
        List<ShopItemDef> available = data.ShopItems.Where(i => i.MinStage <= stage).ToList();

        // Training: the best method it can afford, in the top share of its settlements.
        ShopItemDef? training = available.Where(i => i.Category == ItemCategory.Training)
            .Where(i => i.Price <= realm.Coins * militaryShare)
            .MaxBy(i => data.TrainingsById[i.GrantsId].Tier);
        if (training is not null && realm.Coins - _reserve >= training.Price)
        {
            int tier = data.TrainingsById[training.GrantsId].Tier;
            int camps = Math.Max(1, (int)Math.Ceiling(realm.Settlements.Count * militaryShare));
            foreach (Settlement s in realm.Settlements.OrderByDescending(s => s.Population).ThenBy(s => s.Id, StringComparer.Ordinal).Take(camps))
            {
                int current = s.TrainingId is not null && data.TrainingsById.TryGetValue(s.TrainingId, out TrainingDef? t) ? t.Tier : 0;
                if (current < tier && training.Price <= realm.Coins * militaryShare)
                    BuyAndPlace(realm, data, training.Id, s.Id);
            }
        }

        // Weapons: upgrade each unit to the strongest affordable gear.
        foreach (ArmyUnit unit in realm.Army.Where(u => u.Count > 0 && u.DetachedFromId is null).OrderBy(u => u.Id, StringComparer.Ordinal).ToList())
        {
            double current = unit.GearId is not null && data.GearById.TryGetValue(unit.GearId, out GearDef? g) ? g.PowerMultiplier : 1;
            ShopItemDef? weapon = available.Where(i => i.Category == ItemCategory.Weapon)
                .Where(i => data.GearById[i.GrantsId].PowerMultiplier > current && i.Price <= (realm.Coins - _reserve) * militaryShare)
                .MaxBy(i => data.GearById[i.GrantsId].PowerMultiplier);
            if (weapon is not null) BuyAndPlace(realm, data, weapon.Id, unit.Id);
        }

        // Formation: the strongest one unlocked (free to change).
        FormationDef best = data.Formations.Where(f => f.MinStage <= stage).MaxBy(f => f.PowerMultiplier)!;
        foreach (ArmyUnit unit in realm.Army.Where(u => u.FormationId != best.Id))
            GodActions.SetFormation(realm, data, unit.Id, best.Id);
    }

    /// <summary>Buys a card and places it, unless that would eat into the blessing savings.</summary>
    private void BuyAndPlace(Realm realm, GameData data, string itemId, string target)
    {
        if (realm.Coins - _reserve < data.ShopItemsById[itemId].Price) return;
        if (GodActions.Buy(realm, data, itemId).Success)
            GodActions.Place(realm, data, itemId, target);
    }

    /// <summary>Runs a paid action only if it leaves the blessing savings untouched.</summary>
    private void Spend(Realm realm, long price, Func<ActionResult> action)
    {
        if (realm.Coins - _reserve >= price) action();
    }
}
