using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Time;

/// <summary>What happened during a catch-up.</summary>
public sealed record CatchUpResult(
    long Ticks,
    TimeSpan RealTime,
    long SpeedCost,
    bool SpeedDropped,
    bool Capped,
    List<ChronicleEntry> Entries);

/// <summary>
/// Links realm time to real time. At x1 one season passes per real hour, so a
/// realm year takes 4 hours, and 6 realm years pass per real day. When a realm is
/// opened, every season since it was last simulated is run ("offline catch-up").
/// </summary>
public static class TimeController
{
    /// <summary>
    /// Simulates every season owed between <see cref="Realm.LastSimulatedUtc"/> and
    /// <paramref name="nowUtc"/>. Paid speeds are charged for the real time they ran;
    /// if the coins run out, time drops back to x1 for the rest.
    /// </summary>
    public static CatchUpResult CatchUp(Realm realm, GameData data, DateTimeOffset nowUtc)
    {
        if (nowUtc <= realm.LastSimulatedUtc)
            return new CatchUpResult(0, TimeSpan.Zero, 0, false, false, []);

        TimeSpan elapsed = nowUtc - realm.LastSimulatedUtc;
        TimeSpan max = TimeSpan.FromDays(data.Balance.MaxOfflineDays);
        bool capped = elapsed > max;
        if (capped) elapsed = max; // very long absences only count up to the cap

        // ---- Work out how much of the time ran at the paid speed ----
        int speed = Math.Max(1, realm.SpeedMultiplier);
        long costPerDay = data.Balance.SpeedOptions.FirstOrDefault(o => o.Multiplier == speed)?.CostPerDay ?? 0;

        double fastHours = elapsed.TotalHours;
        double slowHours = 0;
        long cost = 0;
        bool dropped = false;

        if (speed > 1 && costPerDay > 0)
        {
            double affordableHours = realm.Coins * 24.0 / costPerDay;
            if (affordableHours < fastHours)
            {
                slowHours = fastHours - affordableHours;
                fastHours = affordableHours;
                dropped = true;
            }
            cost = Math.Min(realm.Coins, (long)Math.Ceiling(costPerDay * fastHours / 24.0));
        }
        else if (speed == 1)
        {
            fastHours = 0;
            slowHours = elapsed.TotalHours;
        }
        // (A speed above x1 with no cost simply runs all the time fast, uncharged.)

        // ---- Charge, then simulate ----
        realm.Coins -= cost;
        if (dropped) realm.SpeedMultiplier = 1;

        // At x1 one tick = one real hour; at xN, N ticks per real hour.
        double exactTicks = fastHours * speed + slowHours;
        long ticks = (long)Math.Floor(exactTicks);

        List<ChronicleEntry> entries = TickEngine.Advance(realm, data, ticks);

        if (dropped)
        {
            realm.AddChronicle("Your coins ran out, and time slowed back to its natural pace (x1).", data.Balance.ChronicleLength);
            entries.Add(realm.Chronicle[^1]);
        }

        // Keep the leftover fraction of a tick for next time, so short, frequent
        // catch-ups lose no time. It's converted back to real time at the current speed.
        double leftoverRealHours = (exactTicks - ticks) / Math.Max(1, realm.SpeedMultiplier);
        realm.LastSimulatedUtc = nowUtc - TimeSpan.FromHours(leftoverRealHours);

        return new CatchUpResult(ticks, elapsed, cost, dropped, capped, entries);
    }
}
