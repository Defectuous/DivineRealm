using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;
using DivineRealm.Sim.Time;

namespace DivineRealm.Client.Backends;

/// <summary>
/// Offline play: the realm is a JSON file on this computer and the simulation runs here,
/// exactly as in Phase 2. (Offline realms can't be raided or traded, so the sandbox
/// "skip years" is allowed here.)
/// </summary>
public sealed class LocalBackend : IRealmBackend
{
    private readonly GameData _data;
    private readonly Realm _realm;
    public string SavePath { get; }

    public bool IsOnline => false;

    private LocalBackend(GameData data, Realm realm, string savePath)
    {
        _data = data;
        _realm = realm;
        SavePath = savePath;
    }

    /// <summary>Opens the realm saved at <paramref name="savePath"/>, or null if there's none.</summary>
    public static LocalBackend? Open(GameData data, string savePath)
    {
        if (!File.Exists(savePath)) return null;
        var backend = new LocalBackend(data, RealmSerializer.Load(savePath), savePath);
        if (WorldGenerator.EnsureMap(backend._realm, data)) backend.Save(); // older saves get a map
        return backend;
    }

    public static LocalBackend Create(GameData data, string savePath, string name)
    {
        ulong seed = (ulong)DateTime.UtcNow.Ticks * 0x9E3779B97F4A7C15UL; // the clock, scrambled
        var backend = new LocalBackend(data, RealmGenerator.Generate(data, seed, name, DateTimeOffset.UtcNow), savePath);
        backend.Save();
        return backend;
    }

    public void Save() => RealmSerializer.Save(_realm, SavePath);

    // Local work finishes immediately, so these return already-completed Tasks.
    public Task<BackendReply> LoadAsync() => Task.FromResult(Run(null));
    public Task<BackendReply> ActAsync(GameAction action) => Task.FromResult(Run(action));

    private BackendReply Run(GameAction? action)
    {
        // Settle real time first, at the old speed and prices.
        CatchUpResult caughtUp = TimeController.CatchUp(_realm, _data, DateTimeOffset.UtcNow);
        var entries = new List<ChronicleEntry>(caughtUp.Entries);

        ActionResult? result = null;
        bool inChronicle = false;
        if (action is not null)
        {
            ChronicleEntry? lastBefore = _realm.Chronicle.Count > 0 ? _realm.Chronicle[^1] : null;
            result = Apply(action);
            int start = lastBefore is null ? 0 : _realm.Chronicle.LastIndexOf(lastBefore) + 1;
            var written = _realm.Chronicle.Skip(start).ToList();
            entries.AddRange(written);
            inChronicle = written.Count > 0;
        }

        if (caughtUp.Ticks > 0 || caughtUp.SpeedCost > 0 || result?.Success == true) Save();
        return new BackendReply(_realm, caughtUp.Ticks, caughtUp.RealTime, caughtUp.SpeedCost, caughtUp.Capped, result, inChronicle, entries);
    }

    // Pattern matching on the action's type, like Python's `match`/`case`.
    private ActionResult Apply(GameAction action) => action switch
    {
        GameAction.Buy a => GodActions.Buy(_realm, _data, a.ItemId, a.Quantity),
        GameAction.Place a => GodActions.Place(_realm, _data, a.ItemId, a.TargetId),
        GameAction.Sell a => GodActions.Sell(_realm, _data, a.Id, a.Quantity),
        GameAction.Ascend a => GodActions.Ascend(_realm, _data, a.SettlementId),
        GameAction.Command a => GodActions.IssueCommand(_realm, _data, a.CommandId, a.TargetId),
        GameAction.Speed a => GodActions.SetSpeed(_realm, _data, a.Multiplier),
        GameAction.Formation a => GodActions.SetFormation(_realm, _data, a.UnitId, a.FormationId),
        GameAction.Raid => new ActionResult(false, "Rival gods live on the server. Play online to raid them."),
        _ => throw new NotSupportedException(action.ToString()),
    };

    /// <summary>SANDBOX: runs whole years instantly (offline only).</summary>
    public List<ChronicleEntry> AdvanceYears(int years)
    {
        List<ChronicleEntry> entries = TickEngine.Advance(_realm, _data, (long)years * Realm.TicksPerYear);
        Save();
        return entries;
    }
}
