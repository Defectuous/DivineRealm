using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Realmforge.Server.Storage;
using Realmforge.Sim;
using Realmforge.Sim.Time;
using Realmforge.Sim.Zones;

namespace Realmforge.Server.Realms;

/// <summary>
/// Loads, advances and saves realms. Every change goes through <see cref="UpdateAsync{T}"/>,
/// which first brings the realm up to "now", so a player always sees the present.
/// </summary>
public sealed class RealmService(GameDb db, TimeProvider clock)
{
    private const int MaxRetries = 5;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<bool> ExistsAsync(Guid accountId) => db.Realms.AnyAsync(r => r.AccountId == accountId);

    /// <summary>Creates the account's realm. Returns null if it already has one.</summary>
    public async Task<RealmView?> CreateAsync(Guid accountId, string name)
    {
        if (await ExistsAsync(accountId)) return null;

        DateTime now = Now;
        // A random seed from the operating system's secure generator. From here on,
        // everything random in the realm comes from this seed, so it can be replayed.
        ulong seed = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
        RealmState realm = RealmSim.Create(name, seed, now);

        var record = new RealmRecord
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Name = name,
            StateJson = "",
            CreatedUtc = now,
        };
        Store(record, realm, now);
        db.Realms.Add(record);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException) // two "create" requests at once: the unique index stops the second
        {
            return null;
        }
        return RealmView.From(realm, now);
    }

    /// <summary>The account's realm, brought up to now. Null if it has none.</summary>
    public Task<RealmView?> LoadAsync(Guid accountId) =>
        UpdateAsync(accountId, (realm, now) => RealmView.From(realm, now));

    /// <summary>Starts an ad boost. Null: no realm.</summary>
    public Task<BoostResult?> StartBoostAsync(Guid accountId) =>
        UpdateAsync(accountId, (realm, now) =>
        {
            BoostStart result = Boosts.TryStart(realm, now);
            return new BoostResult(result, RealmView.From(realm, now));
        });

    /// <summary>The realm and its home zone map, brought up to now. Null if there's no realm.</summary>
    public Task<ZoneResponse?> LoadZoneAsync(Guid accountId) =>
        UpdateAsync(accountId, (realm, now) => ZoneResponse.From(realm, now, changed: 0));

    /// <summary>
    /// Applies a player order to the zone (mark a field, place walls, set a priority...).
    /// The order returns how many things it changed; 0 means it wasn't allowed.
    /// </summary>
    public Task<ZoneResponse?> ZoneOrderAsync(Guid accountId, Func<Zone, int> order) =>
        UpdateAsync(accountId, (realm, now) =>
        {
            int changed = order(RealmSim.EnsureZone(realm));
            return ZoneResponse.From(realm, now, changed);
        });

    /// <summary>
    /// Loads the realm, simulates it up to now, applies <paramref name="change"/> and saves.
    /// If someone else saved it in the meantime, starts again on their version.
    /// C# vs Python: Func&lt;A, B, T&gt; is a function type, like Callable[[A, B], T].
    /// </summary>
    private async Task<T?> UpdateAsync<T>(Guid accountId, Func<RealmState, DateTime, T> change) where T : class
    {
        for (int attempt = 1; ; attempt++)
        {
            RealmRecord? record = await db.Realms.SingleOrDefaultAsync(r => r.AccountId == accountId);
            if (record is null) return null;

            DateTime now = Now;
            RealmState realm = RealmSerializer.FromJson(record.StateJson);
            RealmSim.AdvanceTo(realm, now);
            T result = change(realm, now);
            Store(record, realm, now);
            try
            {
                await db.SaveChangesAsync();
                return result;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxRetries)
            {
                db.ChangeTracker.Clear(); // forget our stale copy and load the fresh one
            }
        }
    }

    /// <summary>Writes the realm into its database row, with the copied columns kept in step.</summary>
    internal static void Store(RealmRecord record, RealmState realm, DateTime now)
    {
        record.StateJson = RealmSerializer.ToJson(realm);
        record.NextDayUtc = RealmSim.NextDayEndsUtc(realm);
        record.UpdatedUtc = now;
        record.Version++;
    }
}

public sealed record BoostResult(BoostStart Result, RealmView Realm);

/// <summary>The realm with its zone map. <c>Changed</c> says how much a player order changed (0 = refused).</summary>
public sealed record ZoneResponse(RealmView Realm, ZoneView Zone, int Changed)
{
    public static ZoneResponse From(RealmState realm, DateTime now, int changed) =>
        new(RealmView.From(realm, now), ZoneView.From(RealmSim.EnsureZone(realm)), changed);
}

/// <summary>
/// What the client is sent about its realm. Besides the numbers, it includes what the
/// client needs to keep the clock moving smoothly between requests: the server's time,
/// how fast realm time runs right now, and when a boost ends.
/// </summary>
public sealed record RealmView(
    string Name,
    string Rank,
    long Year,
    string Season,
    int DayOfSeason,
    double DayProgress,
    long RealmMs,
    double Faith,
    double FaithPerDay,
    int Believers,
    int Speed,
    long RealmMsPerRealMs,
    DateTime? BoostEndsUtc,
    int BoostsLeftToday,
    DateTime NextDayUtc,
    DateTime ServerTimeUtc,
    DateTime CreatedUtc)
{
    public static RealmView From(RealmState realm, DateTime now)
    {
        RealmDate date = Calendar.DateAt(realm.RealmMs);
        int speed = Boosts.SpeedAt(realm, realm.SimulatedToUtc);
        return new RealmView(
            realm.Name, realm.Rank,
            date.Year, date.Season.ToString(), date.DayOfSeason, date.DayProgress, realm.RealmMs,
            realm.Faith, realm.FaithPerDay, realm.Believers,
            speed, Calendar.RealmMsPerRealMs * speed, realm.BoostEndsUtc, Boosts.LeftToday(realm, now),
            RealmSim.NextDayEndsUtc(realm), realm.SimulatedToUtc, realm.CreatedUtc);
    }
}
