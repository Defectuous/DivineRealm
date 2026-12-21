namespace DivineRealm.Sim.Models;

/// <summary>
/// Marks a realm as an NPC god's and describes how that god plays. Player realms have none
/// (<see cref="Realm.Npc"/> is null).
/// </summary>
public sealed class NpcProfile
{
    /// <summary>Shown after the realm's name: "Vashkor the Iron".</summary>
    public required string Title { get; init; }
    /// <summary>The fastest speed this god will use, once unlocked. Gives the pool a spread
    /// of ages: slow gods stay young for weeks, fast ones race ahead.</summary>
    public required int SpeedCap { get; init; }
    /// <summary>0..1: how much of its wealth and people the god puts into war (GodAi).</summary>
    public required double MilitaryShare { get; init; }
    /// <summary>0..1: how eager it is to raid players (scales the chance of a raid).</summary>
    public required double Aggression { get; init; }
}
