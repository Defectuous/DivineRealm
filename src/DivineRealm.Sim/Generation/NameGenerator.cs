using DivineRealm.Sim.Core;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Generation;

/// <summary>Makes up place names from syllables, using the realm's seeded RNG (so names are deterministic too).</summary>
public static class NameGenerator
{
    // C# vs Python: `static readonly string[]` is a module-level constant list.
    private static readonly string[] Starts = ["Ka", "Mor", "El", "Thal", "Ves", "Dra", "Ash", "Ul", "Bri", "Syl", "Or", "Fen", "Gal", "Ny", "Tor", "Har", "Ise", "Quen"];
    private static readonly string[] Middles = ["", "", "a", "e", "i", "o", "ra", "ri", "lo", "ve", "an", "en"];
    private static readonly string[] Ends = ["dor", "mir", "wyn", "th", "gar", "rin", "las", "mere", "vale", "dun", "ra", "sk", "ion", "eth"];
    private static readonly string[] TownSuffixes = ["", "", "", " Hold", "stead", "ford", "wick", " Hearth", "by"];

    public static string Word(Pcg32 rng) => Pick(rng, Starts) + Pick(rng, Middles) + Pick(rng, Ends);

    public static string SettlementName(Pcg32 rng) => Word(rng) + Pick(rng, TownSuffixes);

    public static string RegionName(Pcg32 rng, Biome biome)
    {
        // A switch expression picks the word list for the biome.
        string[] nouns = biome switch
        {
            Biome.Grassland => ["Plains", "Meadows", "Steppe", "Vale"],
            Biome.Forest => ["Wood", "Forest", "Weald", "Thicket"],
            Biome.Mountain => ["Peaks", "Heights", "Crags", "Range"],
            Biome.Desert => ["Sands", "Wastes", "Dunes", "Barrens"],
            Biome.Tundra => ["Tundra", "Frostlands", "Wilds", "Expanse"],
            Biome.Wetland => ["Marsh", "Fens", "Bog", "Mire"],
            Biome.Coast => ["Coast", "Shore", "Strand", "Bay"],
            _ => ["Lands"],
        };
        return $"{Word(rng)} {Pick(rng, nouns)}";
    }

    private static string Pick(Pcg32 rng, string[] options) => options[rng.NextInt(options.Length)];
}
