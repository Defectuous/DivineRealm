using System.Text.Json;

namespace DivineRealm.Client.Net;

/// <summary>Remembered sign-in, so the player doesn't log in every time.</summary>
public sealed record SavedAccount(string ServerUrl, string Token, string DisplayName);

/// <summary>
/// Keeps the last sign-in in a small JSON file in the game's user folder
/// (%APPDATA%\DivineRealm\account.json on Windows). The token is like a password for
/// this game only; signing out deletes the file.
/// </summary>
public static class AccountStore
{
    public static SavedAccount? Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<SavedAccount>(File.ReadAllText(path)) : null;
        }
        catch (JsonException)
        {
            return null; // a damaged file just means "not signed in"
        }
    }

    public static void Save(string path, SavedAccount account)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(account));
    }

    public static void Clear(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
