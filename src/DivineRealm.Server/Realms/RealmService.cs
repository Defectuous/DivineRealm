using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DivineRealm.Server.Npcs;
using DivineRealm.Server.Storage;
using DivineRealm.Sim.Ai;
using DivineRealm.Sim.Combat;
using DivineRealm.Sim.Core;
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
public sealed class RealmService(GameDb db, GameData data, TimeProvider clock, NpcPoolService pool)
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
        RunAsync(accountId, (realm, _) => Task.FromResult(action(realm, data)));

    /// <summary>
    /// The player attacks an NPC god with some of their army units. Both worlds are brought
    /// up to now first; the battle, and a fallen world's replacement, save together.
    /// </summary>
    public Task<RealmEnvelope?> RaidAsync(Guid accountId, Guid npcId, IReadOnlyCollection<string> unitIds) =>
        RunAsync(accountId, async (realm, _) =>
        {
            NpcRealmRecord? record = await pool.Active.SingleOrDefaultAsync(n => n.Id == npcId);
            if (record is null) return ActionResult.Fail("That rival's world is gone.");

            Realm npc = pool.Load(record);
            AttackResult attack = BattleSystem.Attack(realm, unitIds, npc, null, data, NewSeed(), clock.GetUtcNow(), defenderCanFall: true);
            if (!attack.Success) return ActionResult.Fail(attack.Message);

            pool.Store(record, npc);
            if (attack.Report!.WorldFell) pool.Fall(record, accountId);
            return ActionResult.Ok(attack.Message);
        });

    private async Task<RealmEnvelope?> RunAsync(Guid accountId, Func<Realm, RealmRecord, Task<ActionResult>>? action)
    {
        for (int attempt = 1; ; attempt++)
        {
            RealmRecord? record = await db.Realms.SingleOrDefaultAsync(r => r.AccountId == accountId);
            if (record is null) return null;

            Realm realm = RealmSerializer.FromJson(record.StateJson);
            bool upgraded = WorldGenerator.EnsureMap(realm, data); // realms saved before maps existed get one
            CatchUpResult caughtUp = TimeController.CatchUp(realm, data, clock.GetUtcNow());
            var entries = new List<ChronicleEntry>(caughtUp.Entries);

            // Rival gods may have struck while the player was away.
            bool raided = await WrittenBy(realm, entries, () => IncomingRaidAsync(realm, record, caughtUp.Ticks));

            ActionInfo? result = null;
            if (action is not null)
            {
                ActionResult outcome = new(false, "");
                bool wrote = await WrittenBy(realm, entries, async () => { outcome = await action(realm, record); return true; });
                result = new ActionInfo(outcome.Success, outcome.Message, InChronicle: wrote);
            }

            bool changed = upgraded || raided || caughtUp.Ticks > 0 || caughtUp.SpeedCost > 0 || result?.Success == true;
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
                // Another request saved this realm (or the NPC) first. Start again from fresh data.
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>Runs <paramref name="step"/> and adds whatever it wrote to the chronicle to
    /// <paramref name="entries"/>. Returns true if it wrote anything.</summary>
    private static async Task<bool> WrittenBy(Realm realm, List<ChronicleEntry> entries, Func<Task<bool>> step)
    {
        ChronicleEntry? lastBefore = realm.Chronicle.Count > 0 ? realm.Chronicle[^1] : null;
        await step();
        int start = lastBefore is null ? 0 : realm.Chronicle.LastIndexOf(lastBefore) + 1;
        var written = realm.Chronicle.Skip(start).ToList();
        entries.AddRange(written);
        return written.Count > 0;
    }

    /// <summary>
    /// Maybe an NPC god raids this realm. Only once it's old enough to fight; the first time,
    /// the chronicle warns and the clock starts, so the first raid comes later. After that,
    /// at most one raid per MinHoursBetweenRaids, with a chance that grows with the realm
    /// years that just passed. The raider is matched to the realm's defence.
    /// </summary>
    private async Task<bool> IncomingRaidAsync(Realm realm, RealmRecord record, long ticksPassed)
    {
        if (!BattleSystem.CanFight(realm, data)) return false;
        DateTimeOffset now = clock.GetUtcNow();
        NpcGodsDef npcDef = data.Balance.NpcGods;

        if (record.LastRaidedUtc is null)
        {
            record.LastRaidedUtc = now.UtcDateTime;
            realm.AddChronicle("Rival gods have noticed your realm. Train soldiers and build walls: their raids will come.",
                data.Balance.ChronicleLength);
            return true;
        }
        if (ticksPassed <= 0 || now.UtcDateTime - record.LastRaidedUtc.Value < TimeSpan.FromHours(npcDef.MinHoursBetweenRaids))
            return false;

        string? region = BattleSystem.MainRegion(realm);
        if (region is null) return false;
        double defence = BattleSystem.DefencePower(realm, data, region);
        int raidable = (int)data.Balance.Combat.RaidableFromStage;
        List<NpcRealmRecord> rivals = await pool.Active.Where(n => n.Stage >= raidable).ToListAsync();
        rivals = rivals.OrderBy(n => n.Id).ToList(); // a fixed order for the pick below
        var rng = new Pcg32(NewSeed());
        int? pick = NpcGods.ChooseRaider(rivals.Select(n => n.AttackPower).ToList(), defence, data, rng);
        if (pick is null) return false;

        NpcRealmRecord raider = rivals[pick.Value];
        double years = (double)ticksPassed / Realm.TicksPerYear;
        if (!rng.Chance(NpcGods.RaidChance(data, years, raider.Aggression))) return false;

        Realm npc = pool.Load(raider);
        AttackResult raid = NpcGods.Raid(npc, realm, data, NewSeed(), now);
        if (!raid.Success) return false;
        pool.Store(raider, npc);
        record.LastRaidedUtc = now.UtcDateTime;
        return true;
    }

    /// <summary>Battle dice come from a cryptographic RNG: nobody can predict or replay them.</summary>
    private static ulong NewSeed() => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));

    private static RealmEnvelope Envelope(Realm realm, CatchUpResult caughtUp, ActionInfo? result, IReadOnlyList<ChronicleEntry> entries) =>
        new(JsonNode.Parse(RealmSerializer.ToJson(realm))!,
            new CatchUpInfo(caughtUp.Ticks, caughtUp.RealTime.TotalSeconds, caughtUp.SpeedCost, caughtUp.Capped),
            result,
            entries);
}
