namespace Realmforge.Sim.Time;

/// <summary>
/// The realm calendar. At normal speed 1 real day is 1 realm year:
/// 360 realm days in 4 seasons of 90, so one realm day lasts 4 real minutes.
///
/// Realm time is counted in "realm milliseconds" since the realm was born. It's a whole
/// number (long), so it never drifts the way adding up fractions would.
/// </summary>
public static class Calendar
{
    public const int DaysPerSeason = 90;
    public const int SeasonsPerYear = 4;
    public const int DaysPerYear = DaysPerSeason * SeasonsPerYear; // 360

    /// <summary>Realm milliseconds in one realm day (24 realm hours).</summary>
    public const long MsPerDay = 24L * 60 * 60 * 1000;

    /// <summary>
    /// How much faster realm time runs than real time at 1×: a real day (86,400 s)
    /// holds a realm year (360 realm days), so 360 realm ms pass per real ms.
    /// </summary>
    public const long RealmMsPerRealMs = DaysPerYear;

    // C# vs Python: `=>` on a member is a one-line body, like a tiny `def` that returns.
    // `static` means it belongs to the class itself: call it as Calendar.DayNumber(ms),
    // like a @staticmethod in Python.

    /// <summary>Completed realm days since birth (0 during the first day).</summary>
    public static long DayNumber(long realmMs) => realmMs / MsPerDay;

    /// <summary>The date at a given realm time.</summary>
    public static RealmDate DateAt(long realmMs)
    {
        long day = DayNumber(realmMs);
        long year = day / DaysPerYear;
        int dayOfYear = (int)(day % DaysPerYear);
        return new RealmDate(
            Year: year + 1,                                  // years count from 1
            Season: (Season)(dayOfYear / DaysPerSeason),
            DayOfSeason: dayOfYear % DaysPerSeason + 1,      // days count from 1
            DayProgress: (double)(realmMs % MsPerDay) / MsPerDay);
    }
}

public enum Season { Spring, Summer, Autumn, Winter }

/// <summary>
/// A moment on the realm calendar.
/// C# vs Python: a "record" is like a frozen @dataclass. It has value equality, a
/// readable ToString(), and can't be changed after it's made.
/// </summary>
/// <param name="DayProgress">How far through the current day, 0.0 to just under 1.0.</param>
public readonly record struct RealmDate(long Year, Season Season, int DayOfSeason, double DayProgress)
{
    public override string ToString() => $"Year {Year}, {Season} day {DayOfSeason}";
}
