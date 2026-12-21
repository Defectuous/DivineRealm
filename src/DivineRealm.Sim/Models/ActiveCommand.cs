namespace DivineRealm.Sim.Models;

/// <summary>A divine command currently in force, e.g. "focus on farming" in one region.</summary>
public sealed class ActiveCommand
{
    public required string CommandId { get; init; }

    /// <summary>What the god targeted (a settlement or region id), for display.</summary>
    public string? TargetId { get; init; }

    /// <summary>The region the command's effects apply to.</summary>
    public required string RegionId { get; init; }

    /// <summary>The command stops having effect at this tick.</summary>
    public required long ExpiresAtTick { get; init; }
}

/// <summary>
/// One line of the realm's history: "Year 12, Winter: a plague swept through Ashford."
/// Later, the optional LLM narrator can turn these into prose.
/// </summary>
public sealed record ChronicleEntry(long Tick, string Text);
