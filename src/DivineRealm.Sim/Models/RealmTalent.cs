namespace DivineRealm.Sim.Models;

/// <summary>
/// A realm's innate talent, e.g. ("plant_growth", B). The id names a talent
/// definition in the game data, which says what each grade does (+10% plant growth, ...).
/// </summary>
// A `record` (without `struct`) is an immutable class, like @dataclass(frozen=True).
// Talents never change once rolled, so immutable fits.
public sealed record RealmTalent(string TalentId, TalentGrade Grade);
