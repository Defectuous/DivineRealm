// DIVINE REALM: command-line client.
//
// Usage:
//   dotnet run --project src/DivineRealm.Cli                      (default save: saves/realm.json)
//   dotnet run --project src/DivineRealm.Cli -- --save my.json    (another save file)
//
// C# vs Python: this file uses "top-level statements", so the code runs top to
// bottom like a Python script, with no Main() to write.

using System.Text;
using DivineRealm.Cli;
using DivineRealm.Data;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Generation;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

Console.OutputEncoding = Encoding.UTF8; // for ─, █, km² and friends

string savePath = "saves/realm.json";
for (int i = 0; i + 1 < args.Length; i++)
    if (args[i] == "--save") savePath = args[i + 1];

GameData data;
try
{
    data = GameDataLoader.LoadDefault();
}
catch (GameDataException ex)
{
    Ui.Bad(ex.Message);
    return 1; // exit code, like sys.exit(1)
}

Realm realm;
if (File.Exists(savePath))
{
    realm = RealmSerializer.Load(savePath);
    WorldGenerator.EnsureMap(realm, data); // older saves get a map (saved with the next save)
    Ui.Good($"Welcome back. Loaded the realm of {realm.Name} from {savePath}.");
}
else
{
    Ui.Title("DIVINE REALM");
    Console.WriteLine("You are a new god. A pocket world awaits your name.");
    Console.Write("Name your realm: ");
    string name = Console.ReadLine()?.Trim() ?? "";
    if (name.Length == 0) name = "Nameless";

    // A different seed every time: the clock's ticks, scrambled.
    ulong seed = (ulong)DateTime.UtcNow.Ticks * 0x9E3779B97F4A7C15UL;
    realm = RealmGenerator.Generate(data, seed, name, DateTimeOffset.UtcNow);
    RealmSerializer.Save(realm, savePath);

    Ui.Good($"The realm of {name} is born (seed {seed}). Saved to {savePath}.");
    Ui.Dim("Your believers' faith becomes coins. Spend them in the 'shop', then 'place' cards into your realm.");
}

new Game(data, realm, savePath).Run();
return 0;
