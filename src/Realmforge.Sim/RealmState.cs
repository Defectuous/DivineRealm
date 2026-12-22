using System.Text.Json.Serialization;

using Realmforge.Sim.Zones;

namespace Realmforge.Sim;

/// <summary>
/// Everything the server knows about one realm. Saved as one JSON document, so new
/// fields can be added in later steps without changing the database tables.
///
/// The realm has a clock, faith, and its home zone: the tile map where the believers live.
/// </summary>
public sealed class RealmState
{
    // C# vs Python: `{ get; set; }` makes a property, read and written like a plain
    // attribute (realm.Name = "x"). `required` means whoever creates the object must set it,
    // like a dataclass field with no default.

    public required string Name { get; set; }

    /// <summary>Seed for everything random in this realm, so results can be replayed.</summary>
    public required ulong Seed { get; set; }

    /// <summary>When the realm was born (real time, UTC).</summary>
    public required DateTime CreatedUtc { get; set; }

    // ---- Time ----

    /// <summary>Realm milliseconds since birth. See <see cref="Time.Calendar"/>.</summary>
    public long RealmMs { get; set; }

    /// <summary>The real moment up to which the realm has been simulated.</summary>
    public required DateTime SimulatedToUtc { get; set; }

    /// <summary>A running ad boost (10× speed) ends at this real time. Null: no boost.</summary>
    public DateTime? BoostEndsUtc { get; set; }

    /// <summary>The real UTC day the boost count below belongs to.</summary>
    public DateOnly BoostDay { get; set; }

    /// <summary>Boosts started on <see cref="BoostDay"/> (at most 6 a day).</summary>
    public int BoostsUsed { get; set; }

    // ---- The god and the believers ----

    /// <summary>Faith banked by the god. Spent on gifts in later steps.</summary>
    public double Faith { get; set; }

    /// <summary>
    /// The god's divinity rank, from G up to SSS+. Everyone starts at G; the rules for
    /// climbing come in a later step.
    /// </summary>
    public string Rank { get; set; } = "G";

    /// <summary>Believers living in the realm (counted at the end of each day).</summary>
    public int Believers { get; set; }

    /// <summary>The home zone: the colony around the shrine.</summary>
    public Zone? Zone { get; set; }

    /// <summary>Faith each believer gives per realm day.</summary>
    public double FaithPerBeliever { get; set; } = 1.0;

    /// <summary>Faith per realm day from all believers (worked out, not saved).</summary>
    [JsonIgnore]
    public double FaithPerDay => Believers * FaithPerBeliever;
}
