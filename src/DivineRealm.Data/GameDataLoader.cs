using System.Reflection;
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

    /// <summary>
    /// Loads the game data shipped with the program: the loose JSON files next to it
    /// if there are any (so you can edit them and re-run), otherwise the copies embedded
    /// in this DLL (used by the Godot client and exported games, which ship no loose files).
    /// </summary>
    public static GameData LoadDefault() =>
        Directory.Exists(DefaultDirectory) ? LoadFromDirectory(DefaultDirectory) : LoadEmbedded();

    /// <summary>Loads and validates every game data file in <paramref name="directory"/>.</summary>
    public static GameData LoadFromDirectory(string directory) =>
        Load(fileName =>
        {
            string path = Path.Combine(directory, fileName);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }, $"at {directory}");

    /// <summary>Loads the JSON files built into DivineRealm.Data.dll as embedded resources.</summary>
    public static GameData LoadEmbedded()
    {
        // C# vs Python: an embedded resource is a file packed inside the DLL, a bit like
        // importlib.resources reading data files shipped inside a Python package.
        Assembly assembly = typeof(GameDataLoader).Assembly;
        return Load(fileName =>
        {
            using Stream? stream = assembly.GetManifestResourceStream($"GameData.{fileName}");
            if (stream is null) return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }, "embedded in DivineRealm.Data.dll");
    }

    /// <summary>
    /// Reads every file through <paramref name="readFile"/> (file name → text, or null if
    /// missing), then builds and validates the game data. <paramref name="source"/> is only
    /// used in error messages.
    /// </summary>
    private static GameData Load(Func<string, string?> readFile, string source)
    {
        var errors = new List<string>();
        // C# vs Python: a local function, like a nested def. It captures readFile/errors.
        T? Read<T>(string fileName) where T : class => ReadJson<T>(readFile, fileName, source, errors);

        // Each Read<T> call collects errors instead of stopping at the first one,
        // so a designer sees every problem in one go.
        BalanceDef? balance = Read<BalanceDef>("balance.json");
        var stages = Read<List<StageDef>>("stages.json");
        var biomes = Read<List<BiomeDef>>("biomes.json");
        var species = Read<List<SpeciesDef>>("species.json");
        var livestock = Read<List<LivestockDef>>("livestock.json");
        var buildings = Read<List<BuildingDef>>("buildings.json");
        var military = Read<MilitaryFile>("military.json");
        var shop = Read<List<ShopItemDef>>("shop.json");
        var talents = Read<List<TalentDef>>("talents.json");
        var commands = Read<List<CommandDef>>("commands.json");
        var resources = Read<List<ResourceDef>>("resources.json");
        var events = Read<List<EventDef>>("events.json");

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

    private static T? ReadJson<T>(Func<string, string?> readFile, string fileName, string source, List<string> errors) where T : class
    {
        string? json = readFile(fileName);
        if (json is null)
        {
            errors.Add($"{fileName}: file not found {source}");
            return null;
        }

        try
        {
            T? value = JsonSerializer.Deserialize<T>(json, Options);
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
