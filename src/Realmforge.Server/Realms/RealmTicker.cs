using Microsoft.EntityFrameworkCore;
using Realmforge.Server.Storage;
using Realmforge.Sim;

namespace Realmforge.Server.Realms;

/// <summary>
/// Advances every realm whose current day has ended, whether or not its owner is online.
/// Each realm row says when its next day ends (NextDayUtc), so one indexed query finds the
/// realms that are due, and realms in the middle of a day cost nothing.
/// </summary>
public sealed class RealmTicker(GameDb db, TimeProvider clock, ILogger<RealmTicker> log)
{
    /// <summary>Ticks up to <paramref name="batchSize"/> due realms. Returns how many were saved.</summary>
    public async Task<int> TickDueRealmsAsync(int batchSize, CancellationToken cancel = default)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        List<RealmRecord> due = await db.Realms
            .Where(r => r.NextDayUtc <= now)
            .OrderBy(r => r.NextDayUtc)
            .Take(batchSize)
            .ToListAsync(cancel);

        int saved = 0;
        foreach (RealmRecord record in due)
        {
            RealmState realm = RealmSerializer.FromJson(record.StateJson);
            RealmSim.AdvanceTo(realm, now);
            RealmService.Store(record, realm, now);
            try
            {
                await db.SaveChangesAsync(cancel);
                saved++;
            }
            catch (DbUpdateConcurrencyException)
            {
                // The player's own request saved it first, already up to date. Nothing to do.
                db.Entry(record).State = EntityState.Detached;
            }
        }
        if (saved > 0) log.LogDebug("Ticked {Count} realms", saved);
        return saved;
    }
}

/// <summary>
/// Runs the <see cref="RealmTicker"/> every few seconds for as long as the server runs.
/// C# vs Python: a BackgroundService is like an asyncio task started with the app that
/// loops until shutdown. "await" works the same way as in Python's asyncio.
/// </summary>
public sealed class RealmTickWorker(IServiceScopeFactory scopes, TimeProvider clock, IConfiguration config, ILogger<RealmTickWorker> log)
    : BackgroundService
{
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        TimeSpan interval = TimeSpan.FromSeconds(config.GetValue("Realm:TickSeconds", 5.0));
        using var timer = new PeriodicTimer(interval, clock);
        do
        {
            try
            {
                // A fresh scope (and so a fresh database context) for each round.
                using IServiceScope scope = scopes.CreateScope();
                RealmTicker ticker = scope.ServiceProvider.GetRequiredService<RealmTicker>();
                // A full batch means more may be waiting: keep going until caught up.
                while (await ticker.TickDueRealmsAsync(BatchSize, stopping) == BatchSize) { }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Realm tick failed; trying again next round");
            }
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }
}
