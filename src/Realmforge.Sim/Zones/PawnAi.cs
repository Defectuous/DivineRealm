namespace Realmforge.Sim.Zones;

/// <summary>
/// How a believer thinks, one tick at a time:
///   1. Needs drop a little (food, rest, worship). Starving hurts.
///   2. If there's no job, pick one: danger first (guards fight, others flee to the
///      shrine), then urgent needs (eat, sleep, pray), then work in the order of the
///      player's priorities, else wander.
///   3. Carry on with the job: walk there, then do it.
/// </summary>
internal static class PawnAi
{
    /// <summary>The order work types are tried within the same priority number.</summary>
    private static readonly WorkType[] WorkOrder = [WorkType.Build, WorkType.Farm, WorkType.Hunt, WorkType.Gather, WorkType.Haul];

    private const int RepathEvery = 4;

    public static void Tick(Zone zone, Pawn pawn)
    {
        // ---- 1. Needs ----
        bool asleep = pawn.Job is { Kind: JobKind.Sleep } && pawn.Path.Count == 0;
        if (!asleep) pawn.Rest = Math.Max(0, pawn.Rest - ZoneRules.RestPerTick);
        pawn.Food = Math.Max(0, pawn.Food - ZoneRules.FoodPerTick);
        pawn.Worship = Math.Max(0, pawn.Worship - ZoneRules.WorshipPerTick);
        if (pawn.Cooldown > 0) pawn.Cooldown--;
        if (pawn.Food <= 0 && Hurt(zone, pawn, ZoneRules.StarveDamagePerTick, "starved to death")) return;

        // Anyone bitten fights back, guard or not.
        if (pawn.Cooldown == 0 && pawn.Job?.Kind is not (JobKind.Fight or JobKind.Hunt)
            && zone.Animals.Find(a => a.Kind == AnimalKind.Wolf && !a.Leaving && Paths.Adjacent(a.X, a.Y, pawn.X, pawn.Y)) is { } biter)
        {
            biter.Health -= ZoneRules.PawnDamage(pawn.Skill(Skill.Fighting));
            pawn.Cooldown = ZoneRules.AttackCooldown;
            if (biter.Health <= 0) AnimalAi.Kill(zone, biter, pawn);
        }

        // ---- 2. Drop the job if something more important came up ----
        bool raid = zone.RaidActive;
        JobKind? kind = pawn.Job?.Kind;
        if (raid && kind is not (JobKind.Fight or JobKind.Flee)) StopJob(zone, pawn);
        else if (!raid && kind is JobKind.Fight or JobKind.Flee) StopJob(zone, pawn);
        else if (pawn.Food < 0.1 && kind is not (JobKind.Eat or JobKind.Fight or JobKind.Flee) && zone.TotalItems(ItemKind.Food) > 0)
            StopJob(zone, pawn);

        if (pawn.Job is null) Choose(zone, pawn, raid);
        if (pawn.Job is not null) Run(zone, pawn, pawn.Job);
    }

    // ================================================================ Choosing a job

    private static void Choose(Zone zone, Pawn pawn, bool raid)
    {
        if (raid)
        {
            if (pawn.IsGuard && pawn.Health >= ZoneRules.GuardMinHealth && TryFight(zone, pawn)) return;
            if (TryFlee(zone, pawn)) return;
        }
        if (pawn.Food < ZoneRules.EatBelow && TryEat(zone, pawn)) return;
        bool tired = pawn.Rest < ZoneRules.SleepBelow || (ZoneRules.IsNight(zone.Tick) && pawn.Rest < ZoneRules.SleepAtNightBelow);
        if (tired && TrySleep(zone, pawn)) return;
        if (pawn.Worship < ZoneRules.PrayBelow && TryPray(zone, pawn)) return;

        for (int priority = 1; priority <= 4; priority++)
            foreach (WorkType work in WorkOrder)
                if (pawn.Priority(work) == priority && TryWork(zone, pawn, work)) return;

        Wander(zone, pawn);
    }

    private static bool TryWork(Zone zone, Pawn pawn, WorkType work) => work switch
    {
        WorkType.Build => TryConstruct(zone, pawn) || TryDeliver(zone, pawn),
        WorkType.Farm => TryFarm(zone, pawn),
        WorkType.Hunt => TryHunt(zone, pawn),
        WorkType.Gather => TryPickBerries(zone, pawn) || TryChop(zone, pawn),
        WorkType.Haul => TryHaul(zone, pawn),
        _ => false,
    };

    /// <summary>Starts a job toward the tile found by a search, using the route the search returned.</summary>
    private static bool Start(Pawn pawn, JobKind kind, int target, List<int> path, int target2 = -1, int targetId = 0)
    {
        pawn.Job = new Job { Kind = kind, Target = target, Target2 = target2, TargetId = targetId };
        pawn.Path = path;
        return true;
    }

    private static bool Search(Zone zone, Pawn pawn, Func<int, bool> isGoal, out int found, out List<int> path, bool goalMayBeBlocked = false)
    {
        path = [];
        found = -1;
        // First a quick scan: is there any such tile at all? Most of the time there isn't
        // (no ripe crops, no blueprints), and this is far cheaper than walking the map.
        bool any = false;
        for (int i = 0; i < zone.Plants.Length && !any; i++) any = isGoal(i);
        if (!any) return false;
        found = Paths.FindNearest(zone, pawn.X, pawn.Y, isGoal, path, goalMayBeBlocked);
        return found >= 0;
    }

    /// <summary>Is another pawn already working on this tile (or this animal)?</summary>
    private static bool Reserved(Zone zone, Pawn pawn, int tile, int animalId = 0)
    {
        foreach (Pawn other in zone.Pawns)
        {
            if (other == pawn || other.Job is not { } j) continue;
            switch (j.Kind)
            {
                case JobKind.Sow or JobKind.Harvest or JobKind.Chop or JobKind.PickBerries or JobKind.Construct or JobKind.Haul or JobKind.Sleep:
                    if (tile >= 0 && j.Target == tile) return true;
                    break;
                case JobKind.Deliver:
                    if (tile >= 0 && j.Target2 == tile) return true;
                    break;
                case JobKind.Hunt:
                    if (animalId != 0 && j.TargetId == animalId) return true;
                    break;
            }
        }
        return false;
    }

    // ---- Danger ----

    private static bool TryFight(Zone zone, Pawn pawn)
    {
        if (!Search(zone, pawn, i => WolfAt(zone, i) is not null, out int found, out List<int> path)) return false;
        return Start(pawn, JobKind.Fight, found, path, targetId: WolfAt(zone, found)!.Id);
    }

    private static bool TryFlee(Zone zone, Pawn pawn)
    {
        int shrine = zone.Index(zone.ShrineX, zone.ShrineY);
        if (!Search(zone, pawn, i => i == shrine, out _, out List<int> path, goalMayBeBlocked: true)) return false;
        return Start(pawn, JobKind.Flee, shrine, path);
    }

    private static Animal? WolfAt(Zone zone, int i) =>
        zone.Animals.Find(a => a.Kind == AnimalKind.Wolf && !a.Leaving && zone.Index(a.X, a.Y) == i);

    // ---- Needs ----

    private static bool TryEat(Zone zone, Pawn pawn) =>
        Search(zone, pawn, i => zone.ItemAt(i) is { Kind: ItemKind.Food }, out int found, out List<int> path)
        && Start(pawn, JobKind.Eat, found, path);

    private static bool TrySleep(Zone zone, Pawn pawn)
    {
        // A free bed if one can be reached; otherwise sleep right here on the ground.
        if (Search(zone, pawn, i => zone.StructureAt(i) == Structure.Bed && !Reserved(zone, pawn, i), out int bed, out List<int> path))
            return Start(pawn, JobKind.Sleep, bed, path);
        return Start(pawn, JobKind.Sleep, -1, []);
    }

    private static bool TryPray(Zone zone, Pawn pawn)
    {
        int shrine = zone.Index(zone.ShrineX, zone.ShrineY);
        return Search(zone, pawn, i => i == shrine, out _, out List<int> path, goalMayBeBlocked: true)
               && Start(pawn, JobKind.Pray, shrine, path);
    }

    // ---- Work ----

    private static bool TryConstruct(Zone zone, Pawn pawn) =>
        Search(zone, pawn, i => zone.BlueprintAt(i % zone.Width, i / zone.Width) is { WoodNeeded: 0 } && !Reserved(zone, pawn, i),
            out int found, out List<int> path)
        && Start(pawn, JobKind.Construct, found, path);

    private static bool TryDeliver(Zone zone, Pawn pawn)
    {
        if (zone.TotalItems(ItemKind.Wood) == 0) return false;
        if (!Search(zone, pawn, i => zone.BlueprintAt(i % zone.Width, i / zone.Width) is { WoodNeeded: > 0 } && !Reserved(zone, pawn, i),
                out int site, out _)) return false;
        if (!Search(zone, pawn, i => zone.ItemAt(i) is { Kind: ItemKind.Wood }, out int wood, out List<int> path))
            return false;
        return Start(pawn, JobKind.Deliver, wood, path, target2: site);
    }

    private static bool TryFarm(Zone zone, Pawn pawn)
    {
        bool canSow = ZoneSim.SeasonAt(zone.Tick) != Time.Season.Winter;
        if (!Search(zone, pawn, i =>
            {
                Plant plant = zone.PlantAt(i);
                bool ripe = plant == Plant.Crop && zone.Growth[i] >= 1;
                bool sowable = canSow && plant == Plant.None && zone.Farm[i] == 1 && zone.Farmable(i)
                               && zone.BlueprintAt(i % zone.Width, i / zone.Width) is null;
                return (ripe || sowable) && !Reserved(zone, pawn, i);
            }, out int found, out List<int> path)) return false;
        return Start(pawn, zone.PlantAt(found) == Plant.Crop ? JobKind.Harvest : JobKind.Sow, found, path);
    }

    private static bool TryHunt(Zone zone, Pawn pawn)
    {
        int enough = (int)(zone.Pawns.Count * 2.2 * ZoneRules.HuntWhenFoodBelowDays);
        if (zone.TotalItems(ItemKind.Food) >= enough) return false;
        if (!Search(zone, pawn, i => DeerAt(zone, i) is { } d && !Reserved(zone, pawn, -1, d.Id), out int found, out List<int> path))
            return false;
        return Start(pawn, JobKind.Hunt, found, path, targetId: DeerAt(zone, found)!.Id);
    }

    private static Animal? DeerAt(Zone zone, int i) =>
        zone.Animals.Find(a => a.Kind == AnimalKind.Deer && zone.Index(a.X, a.Y) == i);

    private static bool TryPickBerries(Zone zone, Pawn pawn) =>
        Search(zone, pawn, i => zone.PlantAt(i) == Plant.BerryBush && zone.Growth[i] >= 1 && !Reserved(zone, pawn, i),
            out int found, out List<int> path)
        && Start(pawn, JobKind.PickBerries, found, path);

    private static bool TryChop(Zone zone, Pawn pawn)
    {
        int needed = ZoneRules.ChopWhenWoodBelow + zone.Blueprints.Sum(b => b.WoodNeeded);
        if (zone.TotalItems(ItemKind.Wood) + WoodBeingChopped(zone) >= needed) return false;
        return Search(zone, pawn, i => zone.PlantAt(i) == Plant.Tree && !Reserved(zone, pawn, i), out int found, out List<int> path)
               && Start(pawn, JobKind.Chop, found, path);
    }

    private static int WoodBeingChopped(Zone zone) => zone.Pawns.Count(p => p.Job?.Kind == JobKind.Chop) * ZoneRules.TreeWood;

    private static bool TryHaul(Zone zone, Pawn pawn)
    {
        // Only goods lying outside the stockpile, of a kind the stockpile has room for.
        bool foodRoom = StockpileSpot(zone, ItemKind.Food) >= 0, woodRoom = StockpileSpot(zone, ItemKind.Wood) >= 0;
        if (!zone.Items.Any(s => zone.Stockpile[zone.Index(s.X, s.Y)] == 0)) return false;
        return Search(zone, pawn, i =>
            {
                if (zone.Stockpile[i] == 1) return false;
                ItemStack? s = zone.ItemAt(i);
                return s is not null && (s.Kind == ItemKind.Food ? foodRoom : woodRoom) && !Reserved(zone, pawn, i);
            }, out int found, out List<int> path)
            && Start(pawn, JobKind.Haul, found, path);
    }

    /// <summary>A stockpile tile with room for this kind of goods, or -1.</summary>
    private static int StockpileSpot(Zone zone, ItemKind kind)
    {
        for (int i = 0; i < zone.Stockpile.Length; i++)
        {
            if (zone.Stockpile[i] == 0 || !zone.Passable(i)) continue;
            ItemStack? s = zone.ItemAt(i);
            if (s is null || (s.Kind == kind && s.Count < ZoneRules.StackLimit)) return i;
        }
        return -1;
    }

    private static void Wander(Zone zone, Pawn pawn)
    {
        // Drift back toward home when far from the shrine; otherwise mill about nearby.
        bool far = Math.Abs(pawn.X - zone.ShrineX) + Math.Abs(pawn.Y - zone.ShrineY) > 10;
        int cx = far ? zone.ShrineX : pawn.X, cy = far ? zone.ShrineY : pawn.Y;
        int x = Math.Clamp(cx + zone.Rng.Next(-4, 5), 0, zone.Width - 1);
        int y = Math.Clamp(cy + zone.Rng.Next(-4, 5), 0, zone.Height - 1);
        var path = new List<int>();
        if (zone.Passable(zone.Index(x, y))) Paths.PathTo(zone, pawn.X, pawn.Y, zone.Index(x, y), path);
        Start(pawn, JobKind.Wander, zone.Index(x, y), path);
    }

    // ================================================================ Doing the job

    private static void Run(Zone zone, Pawn pawn, Job job)
    {
        switch (job.Kind)
        {
            case JobKind.Hunt or JobKind.Fight:
                RunAttack(zone, pawn, job);
                return;
            case JobKind.Deliver or JobKind.Haul:
                RunCarry(zone, pawn, job);
                return;
        }

        // Every other job: walk to the spot, then work there.
        if (pawn.Path.Count > 0)
        {
            if (!ZoneSim.Step(zone, pawn.Path, out int nx, out int ny, pawn.X, pawn.Y)) { StopJob(zone, pawn); return; }
            (pawn.X, pawn.Y) = (nx, ny);
            return;
        }

        int t = job.Target, tx = t % zone.Width, ty = t / zone.Width;
        switch (job.Kind)
        {
            case JobKind.Wander:
                if (++job.Progress >= 30) Done(pawn); // idle for an hour before looking for work again
                break;

            case JobKind.Eat:
                if (job.Stage == 0)
                {
                    if (ZoneSim.Take(zone, tx, ty, ItemKind.Food, 1) == 0) { Done(pawn); break; }
                    job.Stage = 1;
                }
                if (++job.Progress >= ZoneRules.EatTicks)
                {
                    pawn.Food = Math.Min(1, pawn.Food + ZoneRules.MealNutrition);
                    // Still hungry: have another.
                    if (pawn.Food < 0.8 && zone.ItemAt(tx, ty) is { Kind: ItemKind.Food }) { job.Stage = 0; job.Progress = 0; }
                    else Done(pawn);
                }
                break;

            case JobKind.Sleep:
                bool inBed = t >= 0 && zone.StructureAt(t) == Structure.Bed;
                pawn.Rest = Math.Min(1, pawn.Rest + (inBed ? ZoneRules.BedRestPerTick : ZoneRules.GroundRestPerTick));
                if (pawn.Rest >= 1) Done(pawn);
                break;

            case JobKind.Pray:
                if (++job.Progress >= ZoneRules.PrayTicks)
                {
                    pawn.Worship = Math.Min(1, pawn.Worship + ZoneRules.PrayGain);
                    Done(pawn);
                }
                break;

            case JobKind.Flee:
                break; // wait by the shrine until the raid is over

            case JobKind.Sow:
                if (zone.PlantAt(t) != Plant.None || zone.Farm[t] == 0) { Done(pawn); break; }
                if (Work(zone, pawn, job, Skill.Farming, ZoneRules.SowWork))
                {
                    zone.Plants[t] = (byte)Plant.Crop;
                    zone.Growth[t] = 0;
                    Done(pawn);
                }
                break;

            case JobKind.Harvest:
                if (zone.PlantAt(t) != Plant.Crop || zone.Growth[t] < 1) { Done(pawn); break; }
                if (Work(zone, pawn, job, Skill.Farming, ZoneRules.HarvestWork))
                {
                    zone.Plants[t] = (byte)Plant.None;
                    zone.Growth[t] = 0;
                    ZoneSim.Drop(zone, tx, ty, ItemKind.Food, ZoneRules.CropMeals);
                    Done(pawn);
                }
                break;

            case JobKind.PickBerries:
                if (zone.PlantAt(t) != Plant.BerryBush || zone.Growth[t] < 1) { Done(pawn); break; }
                if (Work(zone, pawn, job, Skill.Gathering, ZoneRules.PickWork))
                {
                    zone.Growth[t] = 0;
                    ZoneSim.Drop(zone, tx, ty, ItemKind.Food, ZoneRules.BerryMeals);
                    Done(pawn);
                }
                break;

            case JobKind.Chop:
                if (zone.PlantAt(t) != Plant.Tree) { Done(pawn); break; }
                if (Work(zone, pawn, job, Skill.Gathering, ZoneRules.ChopWork))
                {
                    zone.Plants[t] = (byte)Plant.None;
                    ZoneSim.Drop(zone, tx, ty, ItemKind.Wood, ZoneRules.TreeWood);
                    Done(pawn);
                }
                break;

            case JobKind.Construct:
                if (zone.BlueprintAt(tx, ty) is not { WoodNeeded: 0 } bp) { Done(pawn); break; }
                bp.Progress += Speed(pawn, Skill.Building);
                if (bp.Progress >= ZoneRules.WorkFor(bp.Kind))
                {
                    zone.Blueprints.Remove(bp);
                    zone.Structures[t] = (byte)bp.Kind;
                    zone.Plants[t] = (byte)Plant.None;
                    Done(pawn);
                    if (!zone.Passable(t)) ZoneSim.Evict(zone, tx, ty);
                }
                break;
        }
    }

    /// <summary>Fetch goods, then take them somewhere: wood to a blueprint, or anything to the stockpile.</summary>
    private static void RunCarry(Zone zone, Pawn pawn, Job job)
    {
        if (pawn.Path.Count > 0)
        {
            if (!ZoneSim.Step(zone, pawn.Path, out int nx, out int ny, pawn.X, pawn.Y)) { StopJob(zone, pawn); return; }
            (pawn.X, pawn.Y) = (nx, ny);
            return;
        }

        int tx = job.Target % zone.Width, ty = job.Target / zone.Width;
        if (job.Stage == 0)
        {
            // Pick up.
            ItemStack? stack = zone.ItemAt(tx, ty);
            if (stack is null) { Done(pawn); return; }
            int want = ZoneRules.StackLimit;
            if (job.Kind == JobKind.Deliver)
            {
                if (zone.BlueprintAt(job.Target2 % zone.Width, job.Target2 / zone.Width) is not { } bp || stack.Kind != ItemKind.Wood)
                { Done(pawn); return; }
                want = bp.WoodNeeded;
            }
            else
            {
                // Hauling: pick the stockpile tile now, then go.
                job.Target2 = StockpileSpot(zone, stack.Kind);
                if (job.Target2 < 0) { Done(pawn); return; }
            }
            pawn.CarryKind = stack.Kind;
            pawn.CarryCount = ZoneSim.Take(zone, tx, ty, stack.Kind, want);
            job.Stage = 1;
            if (!Paths.PathTo(zone, pawn.X, pawn.Y, job.Target2, pawn.Path)) { StopJob(zone, pawn); return; }
            return;
        }

        // Put down.
        int dx = job.Target2 % zone.Width, dy = job.Target2 / zone.Width;
        if (job.Kind == JobKind.Deliver && zone.BlueprintAt(dx, dy) is { } site)
        {
            int used = Math.Min(site.WoodNeeded, pawn.CarryCount);
            site.WoodDelivered += used;
            pawn.CarryCount -= used;
        }
        StopJob(zone, pawn); // drops anything left over right here
    }

    /// <summary>Hunting a deer or fighting a wolf: chase it, hit it when next to it.</summary>
    private static void RunAttack(Zone zone, Pawn pawn, Job job)
    {
        Animal? target = zone.Animals.Find(a => a.Id == job.TargetId);
        if (target is null || (target.Kind == AnimalKind.Wolf && target.Leaving)) { Done(pawn); return; }

        if (Paths.Adjacent(pawn.X, pawn.Y, target.X, target.Y))
        {
            pawn.Path.Clear();
            if (pawn.Cooldown > 0) return;
            Skill skill = job.Kind == JobKind.Hunt ? Skill.Hunting : Skill.Fighting;
            target.Health -= ZoneRules.PawnDamage(pawn.Skill(skill));
            pawn.Cooldown = ZoneRules.AttackCooldown;
            if (target.Kind == AnimalKind.Deer) { target.FleeTicks = 30; (target.FleeFromX, target.FleeFromY) = (pawn.X, pawn.Y); }
            if (target.Health <= 0) AnimalAi.Kill(zone, target, pawn);
            return;
        }

        // Re-plan the chase every few ticks, since the animal moves.
        if (pawn.Path.Count == 0 || zone.Tick % RepathEvery == 0)
        {
            if (!Paths.PathTo(zone, pawn.X, pawn.Y, zone.Index(target.X, target.Y), pawn.Path)) { Done(pawn); return; }
        }
        if (ZoneSim.Step(zone, pawn.Path, out int nx, out int ny, pawn.X, pawn.Y)) (pawn.X, pawn.Y) = (nx, ny);
    }

    /// <summary>Adds a tick of work. True when the job's work is complete.</summary>
    private static bool Work(Zone zone, Pawn pawn, Job job, Skill skill, double needed)
    {
        job.Progress += Speed(pawn, skill);
        return job.Progress >= needed;
    }

    private static double Speed(Pawn pawn, Skill skill) =>
        ZoneRules.WorkSpeed(pawn.Skill(skill)) * (pawn.Worship <= 0 ? ZoneRules.UnhappyWorkSpeed : 1);

    private static void Done(Pawn pawn)
    {
        pawn.Job = null;
        pawn.Path.Clear();
    }

    /// <summary>Abandons the job, putting down anything carried.</summary>
    internal static void StopJob(Zone zone, Pawn pawn)
    {
        if (pawn.CarryCount > 0)
        {
            ZoneSim.Drop(zone, pawn.X, pawn.Y, pawn.CarryKind, pawn.CarryCount);
            pawn.CarryCount = 0;
        }
        Done(pawn);
    }

    /// <summary>Damages a pawn. Returns true if it died.</summary>
    internal static bool Hurt(Zone zone, Pawn pawn, double damage, string cause)
    {
        pawn.Health -= damage;
        if (pawn.Health > 0) return false;
        StopJob(zone, pawn);
        zone.Pawns.Remove(pawn);
        zone.AddLog($"{pawn.Name} {cause}.", LogKind.Bad);
        return true;
    }
}
