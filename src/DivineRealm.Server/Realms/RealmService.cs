using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DivineRealm.Server.Storage;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;
using DivineRealm.Sim.Time;
using Microsoft.EntityFrameworkCore;

namespace DivineRealm.Server.Realms;

/// <summary>What the server sends back about a realm: its full state plus what just happened.</summary>
public sealed record RealmEnvelope(
    JsonNode Realm,                       // the realm, in the same JSON format as a local save
    CatchUpInfo CatchUp,                  // time that passed since it was last loaded
    ActionInfo? Result,                   // the god action's result, if this was an action
    IReadOnlyList<ChronicleEntry> NewEntries);

public sealed record CatchUpInfo(long Ticks, double RealSeconds, long SpeedCost, bool Capped);
/// <summary>A god action's outcome. InChronicle: the action itself wrote history (e.g. a blessing), so clients needn't repeat the message.</summary>
public sealed record ActionInfo(bool Success, string Message, bool InChronicle);

/// <summary>
/// The authority over every realm. Each request: load the realm, simulate up to "now"
/// (the offline catch-up: realms advance only when someone looks, which costs nothing
/// for idle realms and gives identical results thanks to the seeded PRNG), optionally
/// run one god action, then save. Clients never change a realm themselves.
/// </summary>
public sealed class RealmService(GameDb db, GameData data, TimeProvider clock)
{
    private const int MaxSaveAttempts = 3;

    /// <summary>Creates the account's realm. Returns null if it already has one.</summary>
    public async Task<RealmEnvelope?> CreateAsync(Guid accountId, string name)
    {
        if (await db.Realms.AnyAsync(r => r.AccountId == accountId)) return null;

        // The server picks the seed with a cryptographic RNG, so players can't fish for a
        // lucky realm by choosing seeds.
        ulong seed = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
        Realm realm = RealmGenerator.Generate(data, seed, name, clock.GetUtcNow());

        db.Realms.Add(new RealmRecord
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Name = realm.Name,
            StateJson = RealmSerializer.ToJson(realm),
            UpdatedUtc = clock.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync();
        return Envelope(realm, new CatchUpResult(0, TimeSpan.Zero, 0, false, false, []), null, realm.Chronicle);
    }

    /// <summary>Loads the realm, brought up to date. Null if the account has none.</summary>
    public Task<RealmEnvelope?> GetAsync(Guid accountId) => RunAsync(accountId, action: null);

    /// <summary>Runs a god action on the up-to-date realm. Null if the account has none.</summary>
    // C# vs Python: Func<Realm, GameData, ActionResult> is Callable[[Realm, GameData], ActionResult].
    public Task<RealmEnvelope?> ActAsync(Guid accountId, Func<Realm, GameData, ActionResult> action) =>
        RunAsync(accountId, action);

    private async Task<RealmEnvelope?> RunAsync(Guid accountId, Func<Realm, GameData, ActionResult>? action)
    {
        for (int attempt = 1; ; attempt++)
        {
            RealmRecord? record = await db.Realms.SingleOrDefaultAsync(r => r.AccountId == accountId);
            if (record is null) return null;

            Realm realm = RealmSerializer.FromJson(record.StateJson);
            bool upgraded = WorldGenerator.EnsureMap(realm, data); // realms saved before maps existed get one
            CatchUpResult caughtUp = TimeController.CatchUp(realm, data, clock.GetUtcNow());
            var entries = new List<ChronicleEntry>(caughtUp.Entries);

            ActionInfo? result = null;
            if (action is not null)
            {
                ChronicleEntry? lastBefore = realm.Chronicle.Count > 0 ? realm.Chronicle[^1] : null;
                ActionResult outcome = action(realm, data);
                int start = lastBefore is null ? 0 : realm.Chronicle.LastIndexOf(lastBefore) + 1;
                var written = realm.Chronicle.Skip(start).ToList();
                entries.AddRange(written);
                result = new ActionInfo(outcome.Success, outcome.Message, InChronicle: written.Count > 0);
            }

            bool changed = upgraded || caughtUp.Ticks > 0 || caughtUp.SpeedCost > 0 || result?.Success == true;
            if (!changed) return Envelope(realm, caughtUp, result, entries);

            record.StateJson = RealmSerializer.ToJson(realm);
            record.Name = realm.Name;
            record.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
            record.Version++;
            try
            {
                await db.SaveChangesAsync();
                return Envelope(realm, caughtUp, result, entries);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxSaveAttempts)
            {
                // Another request saved this realm first. Start again from its version.
                db.ChangeTracker.Clear();
            }
        }
    }

    private static RealmEnvelope Envelope(Realm realm, CatchUpResult caughtUp, ActionInfo? result, IReadOnlyList<ChronicleEntry> entries) =>
        new(JsonNode.Parse(RealmSerializer.ToJson(realm))!,
            new CatchUpInfo(caughtUp.Ticks, caughtUp.RealTime.TotalSeconds, caughtUp.SpeedCost, caughtUp.Capped),
            result,
            entries);
}
