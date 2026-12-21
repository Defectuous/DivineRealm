using DivineRealm.Data;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Tests.Data;

public class GameDataLoaderTests
{
    [Fact]
    public void ShippedGameDataLoadsWithoutErrors()
    {
        // If someone breaks a JSON file, this test names the problem.
        GameData data = GameDataLoader.LoadDefault();

        Assert.NotEmpty(data.Species);
        Assert.NotEmpty(data.ShopItems);
        Assert.Equal(Enum.GetValues<CivStage>().Length, data.Stages.Count);
        Assert.Equal("Deer", data.SpeciesById["deer"].Name);
    }

    [Fact]
    public void EmbeddedGameDataMatchesTheFiles()
    {
        // The Godot client reads the copies built into the DLL; they must be the same data.
        GameData files = GameDataLoader.LoadFromDirectory(GameDataLoader.DefaultDirectory);
        GameData embedded = GameDataLoader.LoadEmbedded();

        Assert.Equal(files.ShopItems.Select(i => (i.Id, i.Price)), embedded.ShopItems.Select(i => (i.Id, i.Price)));
        Assert.Equal(files.Stages.Select(s => s.AscensionCost), embedded.Stages.Select(s => s.AscensionCost));
        Assert.Equal(files.Species.Count, embedded.Species.Count);
    }

    [Fact]
    public void FaithRisesSteeplyByStage()
    {
        GameData data = GameDataLoader.LoadDefault();
        double barbarian = data.Stage(CivStage.Barbarian).FaithPerCapitaPerDay;
        double ancient = data.Stage(CivStage.Ancient).FaithPerCapitaPerDay;
        double mortal = data.Stage(CivStage.Mortal).FaithPerCapitaPerDay;

        Assert.Equal(100, ancient / barbarian, precision: 6); // spec: Ancient ≈ 100× Barbarian
        Assert.Equal(2.5, mortal / ancient, precision: 6);    // spec: Mortal ≈ 2.5× Ancient
    }

    [Fact]
    public void BrokenReferenceIsReported()
    {
        // Copy the real data to a temp folder, break one reference, and load it.
        string dir = CopyGameDataToTemp();
        try
        {
            string shop = Path.Combine(dir, "shop.json");
            File.WriteAllText(shop, File.ReadAllText(shop).Replace("\"grantsId\": \"shrine\"", "\"grantsId\": \"shrnie\""));

            var ex = Assert.Throws<GameDataException>(() => GameDataLoader.LoadFromDirectory(dir));
            Assert.Contains(ex.Errors, e => e.Contains("shrnie"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TypoedFieldNameIsReported()
    {
        string dir = CopyGameDataToTemp();
        try
        {
            string species = Path.Combine(dir, "species.json");
            File.WriteAllText(species, File.ReadAllText(species).Replace("\"huntable\"", "\"huntible\""));

            var ex = Assert.Throws<GameDataException>(() => GameDataLoader.LoadFromDirectory(dir));
            Assert.Contains(ex.Errors, e => e.StartsWith("species.json"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MissingFileIsReported()
    {
        string dir = CopyGameDataToTemp();
        try
        {
            File.Delete(Path.Combine(dir, "events.json"));

            var ex = Assert.Throws<GameDataException>(() => GameDataLoader.LoadFromDirectory(dir));
            Assert.Contains(ex.Errors, e => e.StartsWith("events.json"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CopyGameDataToTemp()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"divinerealm-data-{Guid.NewGuid()}");
        Directory.CreateDirectory(dir);
        foreach (string file in Directory.GetFiles(GameDataLoader.DefaultDirectory, "*.json"))
            File.Copy(file, Path.Combine(dir, Path.GetFileName(file)));
        return dir;
    }
}
