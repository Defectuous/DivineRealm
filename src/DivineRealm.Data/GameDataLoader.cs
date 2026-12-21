using System.Text.Json;
using System.Text.Json.Serialization;
using DivineRealm.Sim.Definitions;

namespace DivineRealm.Data;

/// <summary>Thrown when game data files are missing, malformed or inconsistent.</summary>
// C# vs Python: `: Exception` means "inherits from Exception", like `class X(Exception)`.
// `(IReadOnlyList<string> errors) : base(...)` is a "primary constructor": the
// parameter is available throughout the class, and is passed on to the parent.
public sealed class GameDataException(IReadOnlyList<string> errors)
    : Exception("Game data is invalid:\n  " + string.Join("\n  ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Loads the JSON files in a GameData folder into a validated <see cref="GameData"/>.
/// </summary>
public static class GameDataLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip, // allow // comments for designers
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // a typo'd field name is an error, not silently ignored
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>The GameData folder copied next to the running program (bin/.../GameData).</summary>
    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "GameData");

    /// <summary>Loads the game data shipped with the program.</summary>
    public static GameData LoadDefault() => LoadFromDirectory(DefaultDirectory);

    /// <summary>Loads and validates every game data file in <paramref name="directory"/>.</summary>
    public static GameData LoadFromDirectory(string directory)
    {
        var errors = new List<string>();

        // Each Read<T> call collects errors instead of stopping at the first one,
        // so a designer sees every problem in one go.
        BalanceDef? balance = Read<BalanceDef>(directory, "balance.json", errors);
        var stages = Read<List<StageDef>>(directory, "stages.json", errors);
        var biomes = Read<List<BiomeDef>>(directory, "biomes.json", errors);
        var species = Read<List<SpeciesDef>>(directory, "species.json", errors);
        var livestock = Read<List<LivestockDef>>(directory, "livestock.json", errors);
        var buildings = Read<List<BuildingDef>>(directory, "buildings.json", errors);
        var military = Read<MilitaryFile>(directory, "military.json", errors);
        var shop = Read<List<ShopItemDef>>(directory, "shop.json", errors);
        var talents = Read<List<TalentDef>>(directory, "talents.json", errors);
        var commands = Read<List<CommandDef>>(directory, "commands.json", errors);
        var resources = Read<List<ResourceDef>>(directory, "resources.json", errors);
        var events = Read<List<EventDef>>(directory, "events.json", errors);

        if (errors.Count > 0 || balance is null)
            throw new GameDataException(errors);

        // `!` tells the compiler "I know this isn't null here". Safe because any
        // null result added an error above, and we've already thrown.
        var data = new GameData(
            balance, stages!, biomes!, species!, livestock!, buildings!,
            military!.Trainings, military.Gear, military.Formations,
            shop!, talents!, commands!, resources!, events!);

        List<string> problems = data.Validate();
        if (problems.Count > 0)
            throw new GameDataException(problems);

        return data;
    }

    private static T? Read<T>(string directory, string fileName, List<string> errors) where T : class
    {
        string path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            errors.Add($"{fileName}: file not found at {path}");
            return null;
        }

        try
        {
            T? value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
            if (value is null) errors.Add($"{fileName}: file is empty or null");
            return value;
        }
        catch (JsonException ex)
        {
            // ex.Message names the JSON path and line of the problem.
            errors.Add($"{fileName}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Shape of military.json, which groups three small lists.</summary>
    private sealed record MilitaryFile
    {
        public required List<TrainingDef> Trainings { get; init; }
        public required List<GearDef> Gear { get; init; }
        public required List<FormationDef> Formations { get; init; }
    }
}
