using System.Text.Json;
using DivineRealm.Sim.Core;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

namespace DivineRealm.Sim.Tests.Persistence;

public class RealmSerializerTests
{
    [Fact]
    public void RoundTripProducesIdenticalJson()
    {
        // Save → load → save again. If both JSON strings match, nothing was lost or changed.
        string first = RealmSerializer.ToJson(TestRealms.Sample());
        string second = RealmSerializer.ToJson(RealmSerializer.FromJson(first));

        Assert.Equal(first, second);
    }

    [Fact]
    public void RoundTripKeepsKeyValues()
    {
        Realm loaded = RealmSerializer.FromJson(RealmSerializer.ToJson(TestRealms.Sample()));

        Assert.Equal("Test Realm", loaded.Name);
        Assert.Equal(13, loaded.Tick);
        Assert.Equal(1_234, loaded.Coins);
        Assert.Equal(TalentGrade.S, loaded.HiddenTalent?.Grade);
        Assert.Equal(512.75, loaded.Settlements[0].Population);
        Assert.Equal(CivStage.Ancient, loaded.Settlements[0].Stage);
        Assert.Equal(["r2"], loaded.Regions[0].NeighborIds);
        Assert.Equal(2, loaded.Inventory.CardCount("oak_grove"));
        Assert.Equal(3, loaded.Inventory.ResourceAmount("dew"));
        Assert.Null(loaded.Army[1].GearId);
    }

    [Fact]
    public void LoadedRealmRollsSameRandomNumbers()
    {
        Realm original = TestRealms.Sample();
        Realm loaded = RealmSerializer.FromJson(RealmSerializer.ToJson(original));

        var rngA = Pcg32.FromState(original.RngState);
        var rngB = Pcg32.FromState(loaded.RngState);
        for (int i = 0; i < 100; i++)
            Assert.Equal(rngA.NextUInt(), rngB.NextUInt());
    }

    [Fact]
    public void NoHiddenTalentRoundTripsAsNull()
    {
        Realm realm = TestRealms.Sample();
        // Build a realm that never sets HiddenTalent, so it stays null.
        var plain = new Realm
        {
            Id = realm.Id, Name = realm.Name, Seed = realm.Seed,
            RngState = realm.RngState, Talent = realm.Talent,
        };

        Realm loaded = RealmSerializer.FromJson(RealmSerializer.ToJson(plain));
        Assert.Null(loaded.HiddenTalent);
    }

    [Fact]
    public void JsonIsReadableAndSkipsComputedValues()
    {
        string json = RealmSerializer.ToJson(TestRealms.Sample());

        Assert.Contains("\"biome\": \"Forest\"", json);   // enums saved by name
        Assert.Contains("\"stage\": \"Ancient\"", json);
        Assert.DoesNotContain("\"year\"", json);          // computed, not stored
        Assert.DoesNotContain("\"totalPopulation\"", json);
    }

    [Fact]
    public void RejectsNewerSaveVersion()
    {
        string json = RealmSerializer.ToJson(TestRealms.Sample())
            .Replace($"\"saveVersion\": {Realm.CurrentSaveVersion}", "\"saveVersion\": 999");

        Assert.Throws<InvalidDataException>(() => RealmSerializer.FromJson(json));
    }

    [Fact]
    public void RejectsMissingRequiredField()
    {
        // A save without a realm name is corrupt and must not load half-empty.
        string json = RealmSerializer.ToJson(TestRealms.Sample())
            .Replace("\"name\": \"Test Realm\",", "");

        Assert.Throws<JsonException>(() => RealmSerializer.FromJson(json));
    }

    [Fact]
    public void RejectsUnknownField()
    {
        string json = RealmSerializer.ToJson(TestRealms.Sample())
            .Replace("\"coins\": 1234", "\"coinz\": 1234");

        Assert.Throws<JsonException>(() => RealmSerializer.FromJson(json));
    }

    [Fact]
    public void SaveAndLoadFile()
    {
        // Path.GetTempPath() is the OS temp folder, like tempfile.gettempdir().
        string path = Path.Combine(Path.GetTempPath(), $"divinerealm-test-{Guid.NewGuid()}.json");
        try
        {
            RealmSerializer.Save(TestRealms.Sample(), path);
            Realm loaded = RealmSerializer.Load(path);

            Assert.Equal("Test Realm", loaded.Name);
            Assert.False(File.Exists(path + ".tmp")); // temp file was swapped in, not left behind
        }
        finally
        {
            File.Delete(path); // `finally` works exactly like Python's
        }
    }
}
