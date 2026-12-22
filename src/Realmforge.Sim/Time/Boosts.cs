namespace Realmforge.Sim.Time;

/// <summary>
/// Ad boosts: watching an ad runs the realm at 10× for 2 real hours, at most 6 times per
/// real day (UTC). Starting one while another runs adds 2 hours to the end.
///
/// The ad itself is not here; the client and server check that part. This only keeps
/// the time rules.
/// </summary>
public static class Boosts
{
    public const int Multiplier = 10;
    public const int PerDay = 6;
    public static readonly TimeSpan Length = TimeSpan.FromHours(2);

    /// <summary>Speed at a real moment: 10 while a boost runs, otherwise 1.</summary>
    public static int SpeedAt(RealmState realm, DateTime utc) =>
        realm.BoostEndsUtc is { } end && utc < end ? Multiplier : 1;

    /// <summary>Boosts still available on the real day containing <paramref name="nowUtc"/>.</summary>
    public static int LeftToday(RealmState realm, DateTime nowUtc) =>
        realm.BoostDay == DateOnly.FromDateTime(nowUtc) ? PerDay - realm.BoostsUsed : PerDay;

    /// <summary>
    /// Starts a boost now. The realm must already be simulated up to <paramref name="nowUtc"/>
    /// (call <see cref="RealmSim.AdvanceTo"/> first), so the past keeps the speed it had.
    /// Returns false, and changes nothing, when today's boosts are used up.
    /// </summary>
    public static bool TryStart(RealmState realm, DateTime nowUtc)
    {
        // The realm only advances in whole milliseconds, so "now" may be up to 1 ms ahead
        // of its clock. The boost starts at the realm's clock, keeping times exact.
        if (nowUtc - realm.SimulatedToUtc >= TimeSpan.FromMilliseconds(1) || nowUtc < realm.SimulatedToUtc)
            throw new InvalidOperationException("Advance the realm to now before starting a boost.");
        nowUtc = realm.SimulatedToUtc;
        if (LeftToday(realm, nowUtc) <= 0) return false;

        DateOnly today = DateOnly.FromDateTime(nowUtc);
        if (realm.BoostDay != today)
        {
            realm.BoostDay = today; // a new day: the count starts again
            realm.BoostsUsed = 0;
        }
        realm.BoostsUsed++;

        // Stack onto a boost that's still running; otherwise start from now.
        DateTime start = realm.BoostEndsUtc is { } end && end > nowUtc ? end : nowUtc;
        realm.BoostEndsUtc = start + Length;
        return true;
    }
}
