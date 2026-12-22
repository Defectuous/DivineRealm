using Realmforge.Sim.Time;

namespace Realmforge.Sim;

/// <summary>
/// Moves a realm forward in time. The server calls <see cref="AdvanceTo"/> with the real
/// time "now"; the realm's clock catches up, and every realm day that finishes on the
/// way runs <see cref="DailyTick"/>.
///
/// Same input, same result: nothing here reads the system clock or uses System.Random,
/// so the server, the tests and a client preview all agree.
/// </summary>
public static class RealmSim
{
    /// <summary>Believers a new realm starts with (the 8 pawns of step 2).</summary>
    public const int StartingBelievers = 8;

    /// <summary>A brand-new realm, born at <paramref name="nowUtc"/>.</summary>
    public static RealmState Create(string name, ulong seed, DateTime nowUtc) => new()
    {
        Name = name,
        Seed = seed,
        CreatedUtc = nowUtc,
        SimulatedToUtc = nowUtc,
        Believers = StartingBelievers,
    };

    /// <summary>
    /// Simulates the realm up to <paramref name="nowUtc"/>. Returns how many realm days
    /// finished. Calling it again with the same time does nothing.
    /// </summary>
    public static long AdvanceTo(RealmState realm, DateTime nowUtc)
    {
        // Whole real milliseconds only: the leftover fraction stays for next time, so many
        // small steps add up to exactly the same as one big step.
        long realMs = (nowUtc - realm.SimulatedToUtc).Ticks / TimeSpan.TicksPerMillisecond;
        if (realMs <= 0) return 0;
        DateTime to = realm.SimulatedToUtc.AddMilliseconds(realMs);

        long realmMs = RealmMsBetween(realm.SimulatedToUtc, to, realm.BoostEndsUtc);
        long dayBefore = Calendar.DayNumber(realm.RealmMs);
        realm.RealmMs += realmMs;
        realm.SimulatedToUtc = to;
        if (realm.BoostEndsUtc is { } end && end <= to) realm.BoostEndsUtc = null; // boost is over

        long daysFinished = Calendar.DayNumber(realm.RealmMs) - dayBefore;
        for (long i = 0; i < daysFinished; i++) DailyTick(realm);
        return daysFinished;
    }

    /// <summary>What happens at the end of every realm day.</summary>
    public static void DailyTick(RealmState realm)
    {
        realm.Faith += realm.FaithPerDay;
    }

    /// <summary>
    /// The real time at which the current realm day ends, if nothing changes the speed
    /// before then. The server uses it to know when a realm needs its next tick.
    /// </summary>
    public static DateTime NextDayEndsUtc(RealmState realm)
    {
        long realmMsLeft = (Calendar.DayNumber(realm.RealmMs) + 1) * Calendar.MsPerDay - realm.RealmMs;
        DateTime at = realm.SimulatedToUtc;

        // First use up any boosted time, at 10×.
        if (realm.BoostEndsUtc is { } end && end > at)
        {
            long boostedRealMs = (long)(end - at).TotalMilliseconds;
            long boostedRealmMs = boostedRealMs * Calendar.RealmMsPerRealMs * Boosts.Multiplier;
            if (realmMsLeft <= boostedRealmMs)
                return at.AddMilliseconds(CeilDiv(realmMsLeft, Calendar.RealmMsPerRealMs * Boosts.Multiplier));
            realmMsLeft -= boostedRealmMs;
            at = end;
        }
        return at.AddMilliseconds(CeilDiv(realmMsLeft, Calendar.RealmMsPerRealMs));
    }

    /// <summary>Realm milliseconds that pass between two real moments, with a boost ending at <paramref name="boostEndsUtc"/>.</summary>
    public static long RealmMsBetween(DateTime fromUtc, DateTime toUtc, DateTime? boostEndsUtc)
    {
        long totalRealMs = (long)(toUtc - fromUtc).TotalMilliseconds;
        long boostedRealMs = 0;
        if (boostEndsUtc is { } end && end > fromUtc)
            boostedRealMs = Math.Min(totalRealMs, (long)(end - fromUtc).TotalMilliseconds);

        long normalRealMs = totalRealMs - boostedRealMs;
        return (normalRealMs + boostedRealMs * Boosts.Multiplier) * Calendar.RealmMsPerRealMs;
    }

    private static long CeilDiv(long a, long b) => (a + b - 1) / b;
}
