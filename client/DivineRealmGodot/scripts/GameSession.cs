using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Engine;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;
using DivineRealm.Sim.Time;

namespace DivineRealm.Client;

/// <summary>
/// The open game: one realm, its game data and its save file. The UI never changes the
/// realm directly; it goes through this class, which runs the action, saves, and raises
/// <see cref="Changed"/> so every panel can redraw. No Godot types here on purpose: the
/// same class could drive a server-backed realm in Phase 3.
/// </summary>
public sealed class GameSession
{
    public GameData Data { get; }
    public Realm Realm { get; }
    public string SavePath { get; }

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

    private GameSession(GameData data, Realm realm, string savePath)
    {
        Data = data;
        Realm = realm;
        SavePath = savePath;
    }

    /// <summary>Opens the realm saved at <paramref name="savePath"/>, or returns null if there's none.</summary>
    public static GameSession? Load(GameData data, string savePath) =>
        File.Exists(savePath) ? new GameSession(data, RealmSerializer.Load(savePath), savePath) : null;

    /// <summary>Creates a brand-new realm and saves it.</summary>
    public static GameSession CreateNew(GameData data, string savePath, string name)
    {
        ulong seed = (ulong)DateTime.UtcNow.Ticks * 0x9E3779B97F4A7C15UL; // the clock, scrambled
        Realm realm = RealmGenerator.Generate(data, seed, name, DateTimeOffset.UtcNow);
        var session = new GameSession(data, realm, savePath);
        session.Save();
        return session;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(SavePath))!);
        RealmSerializer.Save(Realm, SavePath);
    }

    /// <summary>
    /// Runs every season owed since the realm was last simulated (real time keeps
    /// flowing). Cheap to call often: it does nothing until a season is due.
    /// </summary>
    public CatchUpResult CatchUp()
    {
        CatchUpResult result = TimeController.CatchUp(Realm, Data, DateTimeOffset.UtcNow);
        if (result.Ticks > 0 || result.SpeedCost > 0)
        {
            Save();
            if (result.Entries.Count > 0) NewEntries?.Invoke(result.Entries);
            Changed?.Invoke();
        }
        return result;
    }

    /// <summary>Real time until the next season begins at the current speed.</summary>
    public TimeSpan TimeToNextSeason()
    {
        TimeSpan perSeason = TimeSpan.FromHours(1.0 / Math.Max(1, Realm.SpeedMultiplier));
        TimeSpan left = Realm.LastSimulatedUtc + perSeason - DateTimeOffset.UtcNow;
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    /// <summary>
    /// Runs a god action (buy, place, ascend, ...) and, if it worked, saves and
    /// notifies the UI. Example: session.Do((r, d) => GodActions.Buy(r, d, "shrine")).
    /// </summary>
    // C# vs Python: Func<Realm, GameData, ActionResult> is the type of a function taking
    // (Realm, GameData) and returning ActionResult, like Callable[[Realm, GameData], ActionResult].
    public ActionResult Do(Func<Realm, GameData, ActionResult> action)
    {
        // Settle any time owed first, at the old speed and prices (like the CLI does
        // before every command). Matters most when the action changes the speed.
        CatchUp();

        // The chronicle is capped, so compare the last entry rather than the count.
        ChronicleEntry? lastBefore = Realm.Chronicle.Count > 0 ? Realm.Chronicle[^1] : null;
        ActionResult result = action(Realm, Data);
        bool wroteChronicle = false;
        if (result.Success)
        {
            Save();
            // Some actions (ascend, found a city) write to the chronicle; pass those on.
            int start = lastBefore is null ? 0 : Realm.Chronicle.LastIndexOf(lastBefore) + 1;
            if (start < Realm.Chronicle.Count)
            {
                wroteChronicle = true;
                NewEntries?.Invoke(Realm.Chronicle.Skip(start).ToList());
            }
            Changed?.Invoke();
        }
        ActionDone?.Invoke(result, wroteChronicle);
        return result;
    }

    /// <summary>SANDBOX: runs whole years instantly, for testing (like the CLI's "advance").</summary>
    public void AdvanceYears(int years)
    {
        List<ChronicleEntry> entries = TickEngine.Advance(Realm, Data, (long)years * Realm.TicksPerYear);
        Save();
        if (entries.Count > 0) NewEntries?.Invoke(entries);
        Changed?.Invoke();
    }

    /// <summary>Lets panels ask for a redraw after changing view-only state.</summary>
    public void NotifyChanged() => Changed?.Invoke();
}
