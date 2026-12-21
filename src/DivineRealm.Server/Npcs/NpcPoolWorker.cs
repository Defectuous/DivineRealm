namespace DivineRealm.Server.Npcs;

/// <summary>
/// Keeps the NPC pool alive in the background: every few minutes it tops the pool up to
/// its size and advances every world to now, so rivals grow even when nobody visits them.
/// C# vs Python: a BackgroundService is like an asyncio task started with the app.
/// </summary>
public sealed class NpcPoolWorker(IServiceScopeFactory scopes, NpcOptions options, ILogger<NpcPoolWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (!options.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.IntervalMinutes));
        do
        {
            try
            {
                // A scope per run: a fresh GameDb, like a request gets.
                using IServiceScope scope = scopes.CreateScope();
                NpcPoolService pool = scope.ServiceProvider.GetRequiredService<NpcPoolService>();
                int born = await pool.EnsurePoolAsync();
                int advanced = await pool.AdvanceAllAsync();
                if (born > 0) log.LogInformation("NPC pool: {Born} gods born, {Advanced} worlds advanced.", born, advanced);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "NPC pool update failed; trying again next time.");
            }
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }
}
