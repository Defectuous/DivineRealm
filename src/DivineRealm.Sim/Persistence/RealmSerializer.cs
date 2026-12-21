using System.Text.Json;
using System.Text.Json.Serialization;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Persistence;

/// <summary>
/// Saves and loads a <see cref="Realm"/> as JSON.
/// System.Text.Json is part of .NET itself, so the Sim library still has no
/// outside dependencies.
/// </summary>
// C# vs Python: a `static class` can't be instantiated. It's just a namespace for
// functions, like a Python module of plain `def`s.
public static class RealmSerializer
{
    // Created once and reused: building JsonSerializerOptions is relatively expensive.
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,                                // human-readable save files
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,   // "regionId", not "RegionId"
        Converters = { new JsonStringEnumConverter() },      // enums as names, not numbers
        RespectRequiredConstructorParameters = true,         // missing required data is an error
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // typos in a save are errors too
    };

    /// <summary>Converts a realm to a JSON string.</summary>
    public static string ToJson(Realm realm) => JsonSerializer.Serialize(realm, Options);

    /// <summary>Reads a realm from a JSON string. Throws if the data is invalid or too new.</summary>
    public static Realm FromJson(string json)
    {
        // The `?? throw` means: if the result is null (the JSON was literally "null"),
        // raise instead. `a ?? b` is like Python's `a if a is not None else b`.
        Realm realm = JsonSerializer.Deserialize<Realm>(json, Options)
            ?? throw new InvalidDataException("Save file contains no realm.");

        if (realm.SaveVersion > Realm.CurrentSaveVersion)
            throw new InvalidDataException(
                $"Save version {realm.SaveVersion} is newer than this game supports ({Realm.CurrentSaveVersion}).");

        return realm;
    }

    /// <summary>Writes a realm to a file, creating the folder if needed.</summary>
    public static void Save(Realm realm, string path)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null) Directory.CreateDirectory(folder);

        // Write to a temp file, then swap it in, so a crash mid-save can't leave a
        // half-written (corrupt) save behind.
        string tempPath = path + ".tmp";
        File.WriteAllText(tempPath, ToJson(realm));
        File.Move(tempPath, path, overwrite: true);
    }

    /// <summary>Reads a realm from a file.</summary>
    public static Realm Load(string path) => FromJson(File.ReadAllText(path));
}
