using System.Security.Cryptography;
using DivineRealm.Server.Storage;
using DivineRealm.Sim.Ai;
using DivineRealm.Sim.Combat;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DivineRealm.Server.Npcs;

/// <summary>Settings under "Npc" in appsettings / environment variables.</summary>
public sealed class NpcOptions
{
    /// <summary>Run the background worker that keeps the pool full and advances it.</summary>
    public bool Enabled { get; set; } = true;
    public double IntervalMinutes { get; set; } = 10;
    /// <summary>A new NPC god is born up to this many days in the past (simulated on
    /// creation), so a fresh pool isn't all newborns.</summary>
    public double PreAgeDaysMax { get; set; } = 3;
}

/// <summary>What a player may see of a rival. Powers are rounded: a scout's estimate.</summary>
public sealed record RivalInfo(Guid Id, string Name, string Age, int Soldiers, double AttackPower, double DefencePower, bool CanBeRaided);

/// <summary>
/// The public pool of NPC gods: keeps it full, advances its worlds, and loads/saves them.
/// Scoped (one per request), sharing the request's GameDb, so a battle saves the player's
/// realm and the NPC's in one transaction.
/// </summary>
public sealed class NpcPoolService(GameDb db, GameData data, TimeProvider clock, NpcOptions options)
{
    /// <summary>The worlds still standing.</summary>
    public IQueryable<NpcRealmRecord> Active => db.NpcRealms.Where(n => n.FallenUtc == null);

    /// <summary>Creates NPC gods until the pool has PoolSize of them. Returns how many were born.</summary>
    public async Task<int> EnsurePoolAsync()
    {
        int missing = data.Balance.NpcGods.PoolSize - await Active.CountAsync();
        for (int i = 0; i < missing; i++) Spawn();
        if (missing > 0) await db.SaveChangesAsync();
        return Math.Max(0, missing);
    }

    /// <summary>Adds a newborn NPC god (not saved until the caller saves).</summary>
    public NpcRealmRecord Spawn()
    {
        DateTimeOffset now = clock.GetUtcNow();
        ulong seed = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
        double ageDays = options.PreAgeDaysMax * (RandomNumberGenerator.GetInt32(1000) / 1000.0);
        Realm npc = NpcGods.Create(data, seed, now - TimeSpan.FromDays(ageDays));
        NpcGods.Advance(npc, data, now); // lives its first days at once

        var record = new NpcRealmRecord
        {
            Id = Guid.NewGuid(),
            Name = NpcGods.FullName(npc),
            StateJson = "",
            CreatedUtc = now.UtcDateTime,
        };
        Store(record, npc);
        db.NpcRealms.Add(record);
        return record;
    }

    /// <summary>Loads an NPC world and brings it up to now (its god acting every year).</summary>
    public Realm Load(NpcRealmRecord record)
    {
        Realm npc = RealmSerializer.FromJson(record.StateJson);
        NpcGods.Advance(npc, data, clock.GetUtcNow());
        return npc;
    }

    /// <summary>Writes the world back into its record, with the summary columns (the caller saves).</summary>
    public void Store(NpcRealmRecord record, Realm npc)
    {
        string? main = BattleSystem.MainRegion(npc);
        record.StateJson = RealmSerializer.ToJson(npc);
        record.Stage = (int)npc.HighestStage;
        record.AttackPower = NpcGods.AttackPower(npc, data);
        record.DefencePower = main is null ? 0 : BattleSystem.DefencePower(npc, data, main);
        record.Soldiers = BattleSystem.Soldiers(npc);
        record.Aggression = npc.Npc?.Aggression ?? 0;
        record.UpdatedUtc = clock.GetUtcNow().UtcDateTime;
        record.Version++;
    }

    /// <summary>Advances every standing world to now. A world another request is saving at
    /// the same moment is skipped; it'll be advanced next time.</summary>
    public async Task<int> AdvanceAllAsync()
    {
        int advanced = 0;
        foreach (Guid id in await Active.Select(n => n.Id).ToListAsync())
        {
            NpcRealmRecord? record = await db.NpcRealms.FindAsync(id);
            if (record is null || record.FallenUtc is not null) continue;
            Store(record, Load(record));
            try { await db.SaveChangesAsync(); advanced++; }
            catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); }
        }
        return advanced;
    }

    /// <summary>The standing rivals, youngest age first, as a player's scouts see them.</summary>
    public async Task<List<RivalInfo>> ListAsync()
    {
        CivStage raidable = data.Balance.Combat.RaidableFromStage;
        List<NpcRealmRecord> records = await Active.ToListAsync();
        return records.OrderBy(n => n.Stage).ThenBy(n => n.AttackPower)
            .Select(n => new RivalInfo(n.Id, n.Name, data.Stage((CivStage)n.Stage).Name, Scout(n.Soldiers),
                Scout(n.AttackPower), Scout(n.DefencePower), (CivStage)n.Stage >= raidable))
            .ToList();
    }

    /// <summary>Marks a conquered world as fallen and puts a newborn god in its place.</summary>
    public void Fall(NpcRealmRecord record, Guid conqueror)
    {
        record.FallenUtc = clock.GetUtcNow().UtcDateTime;
        record.FallenToAccountId = conqueror;
        Spawn();
    }

    /// <summary>Scouts give two significant figures: 12,345 → 12,000.</summary>
    private static int Scout(int value) => (int)Scout((double)value);
    private static double Scout(double value)
    {
        if (value < 100) return Math.Round(value);
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)) - 1);
        return Math.Round(value / magnitude) * magnitude;
    }
}
