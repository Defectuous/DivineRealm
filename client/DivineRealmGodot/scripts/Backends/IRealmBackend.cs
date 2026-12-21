using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Client.Backends;

/// <summary>What a backend reports after loading a realm or running an action.</summary>
public sealed record BackendReply(
    Realm Realm,
    long Ticks,                          // seasons that passed in this call
    TimeSpan RealTime,                   // real time those seasons covered
    long SpeedCost,
    bool Capped,                         // offline time was longer than the cap
    ActionResult? Result,                // the action's outcome (null when just loading)
    bool ResultInChronicle,              // the action wrote its own chronicle entry
    IReadOnlyList<ChronicleEntry> NewEntries);

/// <summary>
/// Where the realm lives. C# vs Python: an interface is a list of methods a class promises
/// to have, like a typing.Protocol or an abstract base class with only abstract methods.
/// </summary>
public interface IRealmBackend
{
    /// <summary>True when the server owns the realm (no local simulation, no sandbox).</summary>
    bool IsOnline { get; }

    /// <summary>The realm brought up to "now".</summary>
    // C# vs Python: Task<T> is like an awaitable coroutine returning T (async def ... -> T).
    Task<BackendReply> LoadAsync();

    /// <summary>Runs one god action on the up-to-date realm.</summary>
    Task<BackendReply> ActAsync(GameAction action);
}
