using DivineRealm.Client.Backends;
using DivineRealm.Client.Net;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Time;

namespace DivineRealm.Client;

/// <summary>
/// The open game. The UI never changes the realm directly: it calls <see cref="Do"/>, and
/// this class hands the action to the backend (a local save file, or the game server),
/// takes the up-to-date realm from the reply and raises <see cref="Changed"/> so every
/// panel redraws. Panels don't know or care which backend is in use.
///
/// Online, <see cref="Realm"/> is a fresh object after every reply, so panels must read
/// session.Realm each time instead of keeping their own reference to it.
/// </summary>
public sealed class GameSession
{
    /// <summary>How often, at most, to ask the server for news while waiting for a season.</summary>
    private static readonly TimeSpan OnlinePollInterval = TimeSpan.FromSeconds(15);

    private readonly IRealmBackend _backend;
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;

    public GameData Data { get; }
    public Realm Realm { get; private set; }

    public bool IsOnline => _backend.IsOnline;

    /// <summary>"Offline" or the server address, for the top bar.</summary>
    public string Where => _backend is OnlineBackend online ? online.Server.BaseUrl : "Offline";

    /// <summary>True while a request is on its way (online actions take a moment).</summary>
    public bool Busy { get; private set; }

    // C# vs Python: an `event` is a list of callbacks, like a simple observer:
    //   session.Changed += Redraw;      (subscribe, like callbacks.append(redraw))
    //   Changed?.Invoke();              (call them all; ?. skips it if nobody subscribed)
    /// <summary>Raised after anything about the realm changed.</summary>
    public event Action? Changed;

    /// <summary>Raised with new chronicle entries (from time passing or actions).</summary>
    public event Action<IReadOnlyList<ChronicleEntry>>? NewEntries;

    /// <summary>
    /// Raised after every god action with its result, and whether it already wrote to
    /// the chronicle (so the UI doesn't report the same thing twice).
    /// </summary>
    public event Action<ActionResult, bool>? ActionDone;

    /// <summary>Raised when the server couldn't be reached or refused us (message for the player).</summary>
    public event Action<string>? ConnectionProblem;

    public GameSession(GameData data, IRealmBackend backend, BackendReply first)
    {
        Data = data;
        _backend = backend;
        Realm = first.Realm;
        _lastRefresh = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Call about once a second. When a season is due, fetches the realm again: offline
    /// that runs the simulation here; online it asks the server (rate-limited).
    /// </summary>
    public void Tick()
    {
        if (Busy || TimeToNextSeason() > TimeSpan.Zero) return;
        if (IsOnline && DateTimeOffset.UtcNow - _lastRefresh < OnlinePollInterval) return;

        // `_ =` starts the async work without waiting for it ("fire and forget").
        // Godot runs the continuation back on the main thread, so it's safe to touch the UI.
        _ = RefreshAsync();
    }

    /// <summary>Fetches the realm brought up to now.</summary>
    public async Task RefreshAsync()
    {
        if (Busy) return;
        Busy = true;
        try
        {
            Apply(await _backend.LoadAsync());
        }
        catch (ServerException ex)
        {
            ConnectionProblem?.Invoke(ex.Message);
        }
        finally
        {
            Busy = false;
            _lastRefresh = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>Real time until the next season begins at the current speed.</summary>
    /// <summary>How far through the current season real time has got, 0..1 (1 = the next season is due).</summary>
    public double SeasonProgress()
    {
        double perSeason = TimeController.SeasonLength(Realm, Data).TotalSeconds;
        return Math.Clamp(1 - TimeToNextSeason().TotalSeconds / perSeason, 0, 1);
    }
    public TimeSpan TimeToNextSeason()
    {
        TimeSpan perSeason = TimeController.SeasonLength(Realm, Data);
        TimeSpan left = Realm.LastSimulatedUtc + perSeason - DateTimeOffset.UtcNow;
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    /// <summary>
    /// Runs a god action, e.g. <c>await session.Do(new GameAction.Buy("shrine"))</c>.
    /// The result says whether it worked and why not; it's also raised as ActionDone.
    /// </summary>
    // C# vs Python: `async Task<ActionResult>` is like `async def do(...) -> ActionResult`.
    // Callers that don't need the result can just call it without await.
    public async Task<ActionResult> Do(GameAction action)
    {
        if (Busy)
        {
            var wait = new ActionResult(false, "Still waiting for the last request; try again in a moment.");
            ActionDone?.Invoke(wait, false);
            return wait;
        }

        Busy = true;
        ActionResult result;
        bool inChronicle = false;
        try
        {
            BackendReply reply = await _backend.ActAsync(action);
            result = reply.Result ?? new ActionResult(false, "The server didn't answer the action.");
            inChronicle = reply.ResultInChronicle;
            Apply(reply);
        }
        catch (ServerException ex)
        {
            result = new ActionResult(false, ex.Message);
            ConnectionProblem?.Invoke(ex.Message);
        }
        finally
        {
            Busy = false;
            _lastRefresh = DateTimeOffset.UtcNow;
        }

        ActionDone?.Invoke(result, inChronicle);
        return result;
    }

    /// <summary>Takes a backend reply: the new realm plus any news, then tells the UI.</summary>
    private void Apply(BackendReply reply)
    {
        Realm = reply.Realm;
        if (reply.NewEntries.Count > 0) NewEntries?.Invoke(reply.NewEntries);
        Changed?.Invoke();
    }

    /// <summary>The rival NPC gods (online only; null offline or if the server can't be reached).</summary>
    public async Task<List<RivalView>?> RivalsAsync()
    {
        if (_backend is not OnlineBackend online) return null;
        try { return await online.RivalsAsync(); }
        catch (ServerException ex)
        {
            ConnectionProblem?.Invoke(ex.Message);
            return null;
        }
    }

    /// <summary>True when the sandbox (skip years) is allowed: offline only.</summary>
    public bool CanUseSandbox => _backend is LocalBackend;

    /// <summary>SANDBOX: runs whole years instantly, for testing. Offline only.</summary>
    public void AdvanceYears(int years)
    {
        if (_backend is not LocalBackend local) return;
        List<ChronicleEntry> entries = local.AdvanceYears(years);
        if (entries.Count > 0) NewEntries?.Invoke(entries);
        Changed?.Invoke();
    }

    /// <summary>Saves an offline realm (online realms live on the server).</summary>
    public void Save()
    {
        if (_backend is LocalBackend local) local.Save();
    }

    /// <summary>Lets panels ask for a redraw after changing view-only state.</summary>
    public void NotifyChanged() => Changed?.Invoke();
}
