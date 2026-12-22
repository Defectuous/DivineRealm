using System.Text.Json;

namespace Realmforge.Sim;

/// <summary>
/// Turns a realm into JSON and back, the format the server stores.
/// C# vs Python: System.Text.Json plays the part of Python's json module, but it maps
/// straight to and from typed classes (like pydantic) instead of plain dicts.
/// </summary>
public static class RealmSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string ToJson(RealmState realm) => JsonSerializer.Serialize(realm, Options);

    public static RealmState FromJson(string json) =>
        JsonSerializer.Deserialize<RealmState>(json, Options)
        ?? throw new InvalidDataException("Realm JSON was empty.");
}
