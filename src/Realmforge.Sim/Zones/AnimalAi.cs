namespace Realmforge.Sim.Zones;

/// <summary>
/// Deer graze and wander, and bolt when hurt. Wolves (raids) hunt the nearest believer they
/// can reach, so walls that cut them off really protect the colony; when badly hurt or
/// when the raid runs out they head for the map's edge and leave.
/// </summary>
internal static class AnimalAi
{
    private const int RepathEvery = 4;

    public static void Tick(Zone zone, Animal animal)
    {
        if (animal.Cooldown > 0) animal.Cooldown--;
        if (animal.Kind == AnimalKind.Deer) Deer(zone, animal);
        else Wolf(zone, animal);
    }

    private static void Deer(Zone zone, Animal deer)
    {
        if (deer.FleeTicks > 0)
        {
            deer.FleeTicks--;
            if (zone.Tick % ZoneRules.DeerFleeMoveEvery == 0) StepAwayFrom(zone, deer, deer.FleeFromX, deer.FleeFromY);
            return;
        }
        if (zone.Tick % ZoneRules.DeerMoveEvery == 0 && zone.Rng.Chance(0.3)) RandomStep(zone, deer);
    }

    private static void Wolf(Zone zone, Animal wolf)
    {
        if (!wolf.Leaving && wolf.Health < wolf.MaxHealth * ZoneRules.WolfFleeBelow)
        {
            wolf.Leaving = true;
            wolf.Path.Clear();
        }

        if (wolf.Leaving)
        {
            if (wolf.X == 0 || wolf.Y == 0 || wolf.X == zone.Width - 1 || wolf.Y == zone.Height - 1)
            {
                zone.Animals.Remove(wolf); // gone from the map
                return;
            }
            if (wolf.Path.Count == 0
                && Paths.FindNearest(zone, wolf.X, wolf.Y, i => OnEdge(zone, i), wolf.Path) < 0)
            {
                RandomStep(zone, wolf);
                return;
            }
            Move(zone, wolf);
            return;
        }

        // Bite a believer next to us.
        Pawn? victim = zone.Pawns.Find(p => p.Id == wolf.TargetId);
        if (victim is not null && Paths.Adjacent(wolf.X, wolf.Y, victim.X, victim.Y))
        {
            wolf.Path.Clear();
            if (wolf.Cooldown == 0)
            {
                wolf.Cooldown = ZoneRules.AttackCooldown;
                PawnAi.Hurt(zone, victim, ZoneRules.WolfDamage, "was killed by wolves");
            }
            return;
        }

        // Otherwise hunt the nearest believer we can reach.
        if (wolf.Path.Count == 0 || zone.Tick % RepathEvery == 0)
        {
            int found = Paths.FindNearest(zone, wolf.X, wolf.Y, i => PawnAt(zone, i) is not null, wolf.Path);
            if (found >= 0) wolf.TargetId = PawnAt(zone, found)!.Id;
            else
            {
                // Nobody reachable (walled in?): prowl around.
                wolf.TargetId = 0;
                RandomStep(zone, wolf);
                return;
            }
        }
        Move(zone, wolf);
    }

    /// <summary>An animal dies: it leaves meat behind, and a wolf's death is news.</summary>
    public static void Kill(Zone zone, Animal animal, Pawn killer)
    {
        zone.Animals.Remove(animal);
        bool wolf = animal.Kind == AnimalKind.Wolf;
        ZoneSim.Drop(zone, animal.X, animal.Y, ItemKind.Food, wolf ? ZoneRules.WolfMeals : ZoneRules.DeerMeals);
        if (wolf)
        {
            zone.AddLog($"{killer.Name} killed a wolf.", LogKind.Good);
            if (!zone.RaidActive && zone.RaidEndsTick > 0)
            {
                zone.RaidEndsTick = 0;
                zone.AddLog("The raid is over.", LogKind.Good);
            }
        }
    }

    private static Pawn? PawnAt(Zone zone, int i) => zone.Pawns.Find(p => zone.Index(p.X, p.Y) == i);

    private static bool OnEdge(Zone zone, int i)
    {
        int x = i % zone.Width, y = i / zone.Width;
        return x == 0 || y == 0 || x == zone.Width - 1 || y == zone.Height - 1;
    }

    private static void Move(Zone zone, Animal animal)
    {
        if (ZoneSim.Step(zone, animal.Path, out int x, out int y, animal.X, animal.Y)) (animal.X, animal.Y) = (x, y);
    }

    private static void RandomStep(Zone zone, Animal animal)
    {
        int x = animal.X + zone.Rng.Next(-1, 2), y = animal.Y + zone.Rng.Next(-1, 2);
        if (zone.InBounds(x, y) && zone.Passable(zone.Index(x, y))) (animal.X, animal.Y) = (x, y);
    }

    private static void StepAwayFrom(Zone zone, Animal animal, int fromX, int fromY)
    {
        int bestX = animal.X, bestY = animal.Y;
        int best = Math.Abs(animal.X - fromX) + Math.Abs(animal.Y - fromY);
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int x = animal.X + dx, y = animal.Y + dy;
            if (!zone.InBounds(x, y) || !zone.Passable(zone.Index(x, y))) continue;
            int distance = Math.Abs(x - fromX) + Math.Abs(y - fromY);
            if (distance > best) (best, bestX, bestY) = (distance, x, y);
        }
        (animal.X, animal.Y) = (bestX, bestY);
    }
}
