namespace Realmforge.Sim.Zones;

/// <summary>
/// Every number the zone simulation uses, in one place, so balance is easy to find and tune.
/// (These move to a JSON data file once there's more content to tune.)
/// </summary>
public static class ZoneRules
{
    // ---- Map and time ----
    public const int Width = 48;
    public const int Height = 48;

    /// <summary>One zone tick is 2 realm minutes: 720 ticks per realm day, 3 per real second at 1×.</summary>
    public const long MsPerTick = 2 * 60 * 1000;
    public const int TicksPerDay = 720;
    public const int TicksPerHour = TicksPerDay / 24;

    /// <summary>Night, when pawns go to bed: from 22:00 to 06:00.</summary>
    public static bool IsNight(long tick)
    {
        long hour = tick % TicksPerDay / TicksPerHour;
        return hour >= 22 || hour < 6;
    }

    // ---- Starting package ----
    public const int StartingPawns = 8;
    public const int StartingMeals = 480;     // about 30 days of food for 8
    public const int StartingWood = 60;
    public const int StackLimit = 75;         // items per tile
    public const int StockpileRadius = 3;     // 7×7 around the shrine
    public const int StartingFarmSize = 10;   // a 10×10 field is marked at the start: enough to see out a winter

    // ---- Needs (0 = empty, 1 = full) ----
    public const double FoodPerTick = 1.0 / TicksPerDay;         // empty after a day without eating
    public const double EatBelow = 0.3;
    public const double MealNutrition = 0.45;                     // about 2 meals a day
    public const int EatTicks = 10;
    public const double StarveDamagePerTick = 100.0 / (3 * TicksPerDay); // 3 days at zero food to die

    public const double RestPerTick = 1.0 / TicksPerDay;         // a full day awake empties it
    public const double SleepBelow = 0.25;
    public const double SleepAtNightBelow = 0.8;
    public const double BedRestPerTick = 1.0 / (8 * TicksPerHour);    // 8 hours in a bed
    public const double GroundRestPerTick = 1.0 / (12 * TicksPerHour); // 12 hours on the ground

    public const double WorshipPerTick = 1.0 / (3 * TicksPerDay); // empties over 3 days
    public const double PrayBelow = 0.3;
    public const int PrayTicks = 45;
    public const double PrayGain = 0.6;
    public const double UnhappyWorkSpeed = 0.8;                   // worship empty: works slower

    // ---- Health and combat ----
    public const double PawnMaxHealth = 100;
    public const double HealPerDay = 8;
    public const int AttackCooldown = 3;
    public const double GuardMinHealth = 35;                      // badly hurt guards flee instead

    /// <summary>Damage a pawn deals: 5 at skill 0, 13 at skill 10.</summary>
    public static double PawnDamage(int skill) => 5 + skill * 0.8;

    /// <summary>Work done per tick: 0.6 at skill 0, 1.4 at skill 10.</summary>
    public static double WorkSpeed(int skill) => 0.6 + skill * 0.08;

    // ---- Plants ----
    public const double CropGrowDays = 12;
    public const double GrassGrowthFactor = 0.7;                   // soil is 1.0
    public const int CropMeals = 4;
    public const double SowWork = 15;
    public const double HarvestWork = 15;
    public const double BerryRegrowDays = 10;
    public const int BerryMeals = 3;
    public const double PickWork = 12;
    public const double ChopWork = 45;
    public const int TreeWood = 12;
    public const double TreeSpawnPerDay = 0.4;

    // ---- Building ----
    public const int WallWood = 5;
    public const double WallWork = 50;
    public const int BedWood = 15;
    public const double BedWork = 120;

    public static int WoodFor(Structure kind) => kind switch
    {
        Structure.Wall => WallWood,
        Structure.Bed => BedWood,
        _ => 0,
    };

    public static double WorkFor(Structure kind) => kind switch
    {
        Structure.Wall => WallWork,
        Structure.Bed => BedWork,
        _ => 0,
    };

    // ---- Gathering triggers: pawns hunt and chop on their own when stocks run low ----
    public const int HuntWhenFoodBelowDays = 15;  // meals per pawn per day ≈ 2.2
    public const int ChopWhenWoodBelow = 30;

    // ---- Animals ----
    public const double DeerHealth = 30;
    public const int DeerMeals = 8;
    public const int DeerCapacity = 8;
    public const double DeerArrivePerDay = 0.3;
    public const int DeerMoveEvery = 3;
    public const int DeerFleeMoveEvery = 2;

    public const double WolfHealth = 35;
    public const double WolfDamage = 6;
    public const int WolfMeals = 5;
    public const double WolfFleeBelow = 0.3;      // of max health

    // ---- Raids ----
    public const int FirstRaidMinDay = 15, FirstRaidMaxDay = 25;
    public const int RaidGapMinDays = 12, RaidGapMaxDays = 30;
    public const int RaidLengthTicks = TicksPerDay / 2;  // wolves give up after half a day

    /// <summary>
    /// Raids grow with the realm's age (2 wolves at first, one more every 60 days) but are
    /// never more than half the colony, so a small colony isn't simply wiped out.
    /// </summary>
    public static int RaidSize(long day, int pawns) =>
        (int)Math.Clamp(2 + day / 60, 1, Math.Clamp(pawns / 2, 1, 8));

    // ---- People joining ----
    public const int WandererCap = 8;
    public const double WandererPerDay = 0.1;
    public const double WandererPerDayWhenEmpty = 0.5;

    public const int LogLength = 40;
}
