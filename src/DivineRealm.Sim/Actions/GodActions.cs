using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Time;

namespace DivineRealm.Sim.Actions;

/// <summary>The outcome of a player action: did it work, and a message to show.</summary>
public sealed record ActionResult(bool Success, string Message)
{
    public static ActionResult Ok(string message) => new(true, message);
    public static ActionResult Fail(string message) => new(false, message);
}

/// <summary>
/// Everything the god can do. Every action validates first and changes nothing
/// if it fails, so a bad command never half-applies. The CLI, the Godot client and
/// (later) the server all call these same methods.
/// </summary>
public static class GodActions
{
    // ---------------------------------------------------------------- Shop

    /// <summary>Buys cards from the shop into the inventory.</summary>
    public static ActionResult Buy(Realm realm, GameData data, string itemId, int quantity = 1)
    {
        if (quantity <= 0) return ActionResult.Fail("Quantity must be at least 1.");
        if (!data.ShopItemsById.TryGetValue(itemId, out ShopItemDef? item))
            return ActionResult.Fail($"There is no shop item '{itemId}'.");
        if (realm.HighestStage < item.MinStage)
            return ActionResult.Fail($"{item.Name} needs a settlement at the {data.Stage(item.MinStage).Name} stage.");

        long cost = item.Price * quantity;
        if (realm.Coins < cost)
            return ActionResult.Fail($"{quantity}× {item.Name} costs {cost:N0} coins; you have {realm.Coins:N0}.");

        realm.Coins -= cost;
        realm.Inventory.AddCards(item.Id, quantity);
        return ActionResult.Ok($"Bought {quantity}× {item.Name} for {cost:N0} coins.");
    }

    /// <summary>
    /// Sells a resource (at its sell price) or unused cards (for part of their shop price).
    /// </summary>
    public static ActionResult Sell(Realm realm, GameData data, string id, long quantity)
    {
        if (quantity <= 0) return ActionResult.Fail("Quantity must be at least 1.");

        if (data.ResourcesById.TryGetValue(id, out ResourceDef? resource))
        {
            if (!realm.Inventory.TryRemoveResource(id, quantity))
                return ActionResult.Fail($"You have only {realm.Inventory.ResourceAmount(id):N0} {resource.Name}.");
            long earned = resource.SellPrice * quantity;
            realm.Coins += earned;
            return ActionResult.Ok($"Sold {quantity:N0} {resource.Name} for {earned:N0} coins.");
        }

        if (data.ShopItemsById.TryGetValue(id, out ShopItemDef? item))
        {
            if (quantity > int.MaxValue || !realm.Inventory.TryRemoveCards(id, (int)quantity))
                return ActionResult.Fail($"You have only {realm.Inventory.CardCount(id)} {item.Name} card(s).");
            long earned = (long)(item.Price * data.Balance.CardSellbackFraction) * quantity;
            realm.Coins += earned;
            return ActionResult.Ok($"Sold {quantity}× {item.Name} card back for {earned:N0} coins.");
        }

        return ActionResult.Fail($"'{id}' is not a resource or card you can sell.");
    }

    // ---------------------------------------------------------------- Placing cards

    /// <summary>
    /// Places a card from the inventory into the realm. The target depends on the card:
    /// a region for buildings, plants and creatures; a settlement for training; an army unit for weapons.
    /// </summary>
    public static ActionResult Place(Realm realm, GameData data, string itemId, string targetId)
    {
        if (!data.ShopItemsById.TryGetValue(itemId, out ShopItemDef? item))
            return ActionResult.Fail($"There is no card '{itemId}'.");
        if (realm.Inventory.CardCount(itemId) <= 0)
            return ActionResult.Fail($"You have no {item.Name} card. Buy one first.");

        // Each helper returns a result; only a success consumes the card.
        ActionResult result = item.Category switch
        {
            ItemCategory.Building or ItemCategory.Plant => PlaceBuilding(realm, data, item, targetId),
            ItemCategory.Creature => PlaceCreature(realm, data, item, targetId),
            ItemCategory.Livestock => PlaceLivestock(realm, data, item, targetId),
            ItemCategory.Training => PlaceTraining(realm, data, item, targetId),
            ItemCategory.Weapon => PlaceWeapon(realm, data, item, targetId),
            _ => ActionResult.Fail($"{item.Name} can't be placed."),
        };

        if (result.Success)
            realm.Inventory.TryRemoveCards(itemId);
        return result;
    }

    private static ActionResult PlaceBuilding(Realm realm, GameData data, ShopItemDef item, string regionId)
    {
        Region? region = realm.FindRegion(regionId);
        if (region is null) return ActionResult.Fail($"{item.Name} must be placed in a region (e.g. r1). '{regionId}' isn't one.");

        BuildingDef def = data.BuildingsById[item.GrantsId];
        realm.Buildings.Add(new PlacedBuilding
        {
            Id = realm.NewId("b"),
            BuildingId = def.Id,
            RegionId = region.Id,
            PlacedAtTick = realm.Tick,
            NextOutputTick = def.OutputResourceId is null ? 0 : realm.Tick + ProductionSystem.IntervalTicks(def),
        });

        string reach = def.Radius > 0 ? $" (and regions within {def.Radius})" : "";
        return ActionResult.Ok($"Placed {item.Name} in {region.Name}{reach}.");
    }

    private static ActionResult PlaceCreature(Realm realm, GameData data, ShopItemDef item, string regionId)
    {
        Region? region = realm.FindRegion(regionId);
        if (region is null) return ActionResult.Fail($"Creatures must be released in a region (e.g. r1). '{regionId}' isn't one.");

        SpeciesDef species = data.SpeciesById[item.GrantsId];
        if (!species.Biomes.Contains(region.Biome))
            return ActionResult.Fail($"{species.Name} can't live in {region.Biome}. They need: {string.Join(", ", species.Biomes)}.");

        SpeciesPopulation? pop = realm.Species.FirstOrDefault(p => p.RegionId == region.Id && p.SpeciesId == species.Id);
        if (pop is null)
            realm.Species.Add(new SpeciesPopulation { SpeciesId = species.Id, RegionId = region.Id, Count = item.Quantity });
        else
            pop.Count += item.Quantity;

        return ActionResult.Ok($"Released {item.Quantity:N0} {species.Name} into {region.Name}.");
    }

    private static ActionResult PlaceLivestock(Realm realm, GameData data, ShopItemDef item, string settlementId)
    {
        Settlement? s = realm.FindSettlement(settlementId);
        if (s is null) return ActionResult.Fail($"Livestock must be given to a settlement (e.g. s1). '{settlementId}' isn't one.");

        LivestockDef def = data.LivestockById[item.GrantsId];
        Biome biome = realm.FindRegion(s.RegionId)!.Biome;
        if (!def.Biomes.Contains(biome))
            return ActionResult.Fail($"{def.Name} can't be kept in {biome}. They need: {string.Join(", ", def.Biomes)}.");
        if (s.Stage < def.MinStage)
            return ActionResult.Fail($"{s.Name} must reach the {data.Stage(def.MinStage).Name} stage to keep {def.Name}.");

        Herd? herd = realm.Herds.FirstOrDefault(h => h.SettlementId == s.Id && h.LivestockId == def.Id);
        if (herd is null)
            realm.Herds.Add(new Herd { LivestockId = def.Id, SettlementId = s.Id, Count = item.Quantity });
        else
            herd.Count += item.Quantity;

        return ActionResult.Ok($"{s.Name} now tends {item.Quantity:N0} more {def.Name} (up to {s.Population * def.HeadsPerPerson:N0} with its current people).");
    }

    private static ActionResult PlaceTraining(Realm realm, GameData data, ShopItemDef item, string settlementId)
    {
        Settlement? s = realm.FindSettlement(settlementId);
        if (s is null) return ActionResult.Fail($"Training must be given to a settlement (e.g. s1). '{settlementId}' isn't one.");

        TrainingDef training = data.TrainingsById[item.GrantsId];
        string replaced = s.TrainingId is not null && data.TrainingsById.TryGetValue(s.TrainingId, out TrainingDef? old)
            ? $" It replaces {old.Name}."
            : "";
        s.TrainingId = training.Id;
        return ActionResult.Ok($"{s.Name} now practises {training.Name} (tier {training.Tier} soldiers).{replaced}");
    }

    private static ActionResult PlaceWeapon(Realm realm, GameData data, ShopItemDef item, string unitId)
    {
        ArmyUnit? unit = realm.FindUnit(unitId);
        if (unit is null) return ActionResult.Fail($"Weapons must be given to an army unit (e.g. u1). '{unitId}' isn't one.");
        if (unit.Count <= 0) return ActionResult.Fail($"{unit.Name} has no soldiers to arm.");

        GearDef gear = data.GearById[item.GrantsId];
        unit.GearId = gear.Id;
        return ActionResult.Ok($"{unit.Name} now carry {gear.Name} (×{gear.PowerMultiplier} power).");
    }

    // ---------------------------------------------------------------- Ascension

    /// <summary>
    /// Blesses a settlement into its next civilization stage. Settlements never advance
    /// on their own: they must meet the stage's requirements, and the god must pay its cost.
    /// </summary>
    public static ActionResult Ascend(Realm realm, GameData data, string settlementId)
    {
        Settlement? s = realm.FindSettlement(settlementId);
        if (s is null) return ActionResult.Fail($"There is no settlement '{settlementId}'.");

        CivStage? next = ExpansionSystem.NextStage(realm, s);
        if (next is null)
            return ActionResult.Fail(s.Stage == CivStage.Tier10
                ? $"{s.Name} is at Tier 10. Choose a Growth Road first (see 'commands')."
                : $"{s.Name} has reached the final stage.");

        StageDef stage = data.Stage(next.Value);
        List<string> missing = ExpansionSystem.MissingRequirements(realm, data, s);
        if (missing.Count > 0)
            return ActionResult.Fail($"{s.Name} isn't ready for the {stage.Name} age: {string.Join("; ", missing)}.");
        long cost = RealmStats.BlessingCost(realm, data, s, next.Value);
        if (realm.Coins < cost)
            return ActionResult.Fail($"Blessing {s.Name} into the {stage.Name} age costs {cost:N0} coins; you have {realm.Coins:N0}.");

        bool wasFreeStart = RealmStats.InFreeStart(realm, data) && realm.SpeedMultiplier > 1;
        realm.Coins -= cost;
        WithContext(realm, data, ctx => ExpansionSystem.Advance(ctx, s, next.Value));

        // The first blessing ends the free fast start: slow down if that speed isn't unlocked
        // yet, and say what speed costs from now on.
        if (wasFreeStart && !RealmStats.InFreeStart(realm, data))
        {
            bool slowed = TimeController.EnforceSpeedLock(realm, data);
            double share = RealmStats.SpeedFaithShare(realm, data);
            string how = slowed ? $"Time now flows at x{realm.SpeedMultiplier}" : $"Time keeps flowing at x{realm.SpeedMultiplier}";
            string costNote = share > 0 ? $", kept running by {share:P0} of your believers' faith" : "";
            realm.AddChronicle(
                $"Your free fast start is over. {how}{costNote}. Faster speeds unlock as your believers advance.",
                data.Balance.ChronicleLength);
        }
        return ActionResult.Ok($"{s.Name} has entered the {stage.Name} age! ({(cost == 0 ? "free blessing" : $"−{cost:N0} coins")})");
    }

    // ---------------------------------------------------------------- Divine commands

    public static ActionResult IssueCommand(Realm realm, GameData data, string commandId, string? targetId)
    {
        if (!data.CommandsById.TryGetValue(commandId, out CommandDef? cmd))
            return ActionResult.Fail($"There is no divine command '{commandId}'.");
        if (realm.HighestStage < cmd.MinStage)
            return ActionResult.Fail($"{cmd.Name} needs a settlement at the {data.Stage(cmd.MinStage).Name} stage.");
        if (realm.Coins < cmd.Cost)
            return ActionResult.Fail($"{cmd.Name} costs {cmd.Cost:N0} coins; you have {realm.Coins:N0}.");

        // Resolve the target to a region, and a display name.
        string? regionId = null;
        string targetName = "the realm";
        switch (cmd.Target)
        {
            case CommandTarget.Region:
                Region? region = targetId is null ? null : realm.FindRegion(targetId);
                if (region is null) return ActionResult.Fail($"{cmd.Name} needs a region target (e.g. r2).");
                regionId = region.Id;
                targetName = region.Name;
                break;
            case CommandTarget.Settlement:
                Settlement? s = targetId is null ? null : realm.FindSettlement(targetId);
                if (s is null) return ActionResult.Fail($"{cmd.Name} needs a settlement target (e.g. s1).");
                regionId = s.RegionId;
                targetName = s.Name;
                break;
        }

        ActionResult result = cmd.Action switch
        {
            CommandAction.Modifier => ApplyModifierCommand(realm, cmd, targetId, regionId!, targetName),
            CommandAction.FoundCity => FoundCity(realm, data, regionId!),
            CommandAction.ChooseRoad => ChooseRoad(realm, data, cmd),
            _ => ActionResult.Fail("Unknown command action."),
        };

        if (result.Success)
            realm.Coins -= cmd.Cost;
        return result;
    }

    private static ActionResult ApplyModifierCommand(Realm realm, CommandDef cmd, string? targetId, string regionId, string targetName)
    {
        long ticks = Math.Max(1, (long)Math.Round(cmd.DurationYears * Realm.TicksPerYear));
        realm.ActiveCommands.Add(new ActiveCommand
        {
            CommandId = cmd.Id,
            TargetId = targetId,
            RegionId = regionId,
            ExpiresAtTick = realm.Tick + ticks,
        });
        return ActionResult.Ok($"\"{cmd.Name}\" commanded for {targetName} until {Realm.FormatTick(realm.Tick + ticks)}.");
    }

    private static ActionResult FoundCity(Realm realm, GameData data, string regionId)
    {
        Region target = realm.FindRegion(regionId)!;

        // Settlers come from the largest settlement in the target region or next to it.
        var candidates = realm.Settlements
            .Where(s => s.RegionId == target.Id || target.NeighborIds.Contains(s.RegionId))
            .OrderByDescending(s => s.Population)
            .ToList();
        if (candidates.Count == 0)
            return ActionResult.Fail($"No settlement is in or next to {target.Name} to send settlers.");

        Settlement source = candidates[0];
        if (source.Population < data.Balance.MinPopulationForCommandFounding)
            return ActionResult.Fail($"{source.Name} is too small to send settlers (needs {data.Balance.MinPopulationForCommandFounding:N0} people).");

        Settlement founded = null!; // assigned inside the lambda below
        WithContext(realm, data, ctx =>
        {
            founded = ExpansionSystem.FoundSettlement(ctx, source, target, data.Balance.FoundingPopulationShare);
            ctx.Log($"By divine command, settlers from {source.Name} founded {founded.Name} in {target.Name}.");
        });
        return ActionResult.Ok($"{founded.Population:N0} settlers from {source.Name} founded {founded.Name} ({founded.Id}) in {target.Name}.");
    }

    /// <summary>
    /// Runs engine code outside a tick. It borrows the realm's RNG (e.g. for a town
    /// name) and saves the RNG's new position afterwards, so determinism is kept.
    /// </summary>
    private static void WithContext(Realm realm, GameData data, Action<TickContext> work)
    {
        var rng = Pcg32.FromState(realm.RngState);
        work(new TickContext(realm, data, rng));
        realm.RngState = rng.GetState();
    }

    private static ActionResult ChooseRoad(Realm realm, GameData data, CommandDef cmd)
    {
        if (realm.ChosenRoad is not null)
            return ActionResult.Fail($"Your believers already walk the {data.Stage(realm.ChosenRoad.Value).Name}.");
        realm.ChosenRoad = cmd.Road;
        return ActionResult.Ok($"Tier 10 settlements will now advance into the {data.Stage(cmd.Road!.Value).Name}.");
    }

    // ---------------------------------------------------------------- Time and army

    /// <summary>
    /// Changes time speed. It's paid as time passes, with a share of each season's faith
    /// (free during the free fast start), so any speed is always affordable.
    /// </summary>
    public static ActionResult SetSpeed(Realm realm, GameData data, int multiplier)
    {
        SpeedOptionDef? option = data.Balance.SpeedOptions.FirstOrDefault(o => o.Multiplier == multiplier);
        if (option is null)
            return ActionResult.Fail($"Speed must be one of: {string.Join(", ", data.Balance.SpeedOptions.Select(o => "x" + o.Multiplier))}.");
        if (!TimeController.IsUnlocked(realm, data, option))
            return ActionResult.Fail($"x{multiplier} unlocks when a settlement reaches the {data.Stage(option.UnlockStage).Name} age.");

        realm.SpeedMultiplier = multiplier;
        double yearsPerDay = data.Balance.TicksPerRealDay * multiplier / Realm.TicksPerYear;
        double share = RealmStats.SpeedFaithShare(realm, data);
        string cost = multiplier == 1 ? ""
            : share > 0 ? $"; {share:P0} of your believers' faith keeps it running"
            : "; free until your first blessing";
        return ActionResult.Ok($"Time now flows at x{multiplier} ({yearsPerDay:N0} realm years per real day{cost}).");
    }

    public static ActionResult SetFormation(Realm realm, GameData data, string unitId, string formationId)
    {
        ArmyUnit? unit = realm.FindUnit(unitId);
        if (unit is null) return ActionResult.Fail($"There is no army unit '{unitId}'.");
        if (!data.FormationsById.TryGetValue(formationId, out FormationDef? formation))
            return ActionResult.Fail($"Formations: {string.Join(", ", data.Formations.Select(f => f.Id))}.");
        if (realm.HighestStage < formation.MinStage)
            return ActionResult.Fail($"{formation.Name} needs a settlement at the {data.Stage(formation.MinStage).Name} stage.");

        unit.FormationId = formation.Id;
        return ActionResult.Ok($"{unit.Name} now fight in {formation.Name} formation (×{formation.PowerMultiplier}).");
    }
}
