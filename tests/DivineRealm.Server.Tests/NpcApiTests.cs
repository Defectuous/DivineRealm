using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DivineRealm.Server.Npcs;
using DivineRealm.Server.Storage;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DivineRealm.Server.Tests;

/// <summary>The NPC gods' public pool, raids on them, and their raids on players.</summary>
public class NpcApiTests : IDisposable
{
    private readonly ServerFactory _server = new();

    public void Dispose() => _server.Dispose();

    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonNode>())!;

    /// <summary>Runs <paramref name="work"/> with the server's own services (its database).</summary>
    private async Task<T> WithServices<T>(Func<IServiceProvider, Task<T>> work)
    {
        using IServiceScope scope = _server.Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    /// <summary>Creates the player's realm, then makes it Mortal with an army of <paramref name="soldiers"/>.</summary>
    private async Task<HttpClient> WarriorPlayer(string name, int soldiers)
    {
        HttpClient client = await _server.SignedInClient(name);
        (await client.PostAsJsonAsync("/api/realm", new { name = name + "land" })).EnsureSuccessStatusCode();
        await WithServices(async services =>
        {
            GameDb db = services.GetRequiredService<GameDb>();
            RealmRecord record = await db.Realms.SingleAsync(r => r.Name == name + "land");
            Realm realm = RealmSerializer.FromJson(record.StateJson);
            Settlement home = realm.Settlements[0];
            home.Stage = CivStage.Mortal;
            realm.Army.Add(new ArmyUnit { Id = "u1", Name = "Guard", RegionId = home.RegionId, Count = soldiers, HomeSettlementId = home.Id });
            record.StateJson = RealmSerializer.ToJson(realm);
            await db.SaveChangesAsync();
            return 0;
        });
        return client;
    }

    /// <summary>Fills the pool, then turns its first god into a Mortal-age realm with the given army.</summary>
    private async Task<Guid> PoolWithRival(int soldiers, double aggression = 1)
    {
        return await WithServices(async services =>
        {
            NpcPoolService pool = services.GetRequiredService<NpcPoolService>();
            GameDb db = services.GetRequiredService<GameDb>();
            await pool.EnsurePoolAsync();
            NpcRealmRecord record = await pool.Active.OrderBy(n => n.Id).FirstAsync();
            Realm npc = RealmSerializer.FromJson(record.StateJson);
            npc.Settlements[0].Stage = CivStage.Mortal;
            npc.Army.Clear();
            npc.Army.Add(new ArmyUnit { Id = "u1", Name = "Horde", RegionId = npc.Settlements[0].RegionId, Count = soldiers });
            npc.Npc = new NpcProfile { Title = npc.Npc!.Title, SpeedCap = 1, MilitaryShare = 0, Aggression = aggression };
            pool.Store(record, npc);
            await db.SaveChangesAsync();
            return record.Id;
        });
    }

    [Fact]
    public async Task TheRivalsListShowsTheWholePool()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        int size = await WithServices(async s =>
        {
            await s.GetRequiredService<NpcPoolService>().EnsurePoolAsync();
            return s.GetRequiredService<GameData>().Balance.NpcGods.PoolSize;
        });

        JsonArray rivals = (await Json(await client.GetAsync("/api/rivals"))).AsArray();

        Assert.Equal(size, rivals.Count);
        Assert.All(rivals, r => Assert.False(string.IsNullOrEmpty((string?)r!["name"])));
    }

    [Fact]
    public async Task APlayerRaidOnARivalIsReportedToBothSides()
    {
        HttpClient client = await WarriorPlayer("Ares", 2_000);
        Guid rival = await PoolWithRival(soldiers: 1_500);

        JsonNode raid = await Json(await client.PostAsJsonAsync("/api/realm/raid", new { npcId = rival, unitIds = new[] { "u1" } }));

        Assert.True((bool)raid["result"]!["success"]!, (string?)raid["result"]!["message"]);
        Assert.Single(raid["realm"]!["battleReports"]!.AsArray());
        int npcReports = await WithServices(async s =>
        {
            NpcRealmRecord record = await s.GetRequiredService<GameDb>().NpcRealms.SingleAsync(n => n.Id == rival);
            return RealmSerializer.FromJson(record.StateJson).BattleReports.Count;
        });
        Assert.Equal(1, npcReports);
    }

    [Fact]
    public async Task ConqueringARivalGivesItsSpoilsAndANewGodTakesItsPlace()
    {
        HttpClient client = await WarriorPlayer("Ares", 50_000);
        Guid rival = await PoolWithRival(soldiers: 5);

        JsonNode raid = await Json(await client.PostAsJsonAsync("/api/realm/raid", new { npcId = rival, unitIds = new[] { "u1" } }));

        JsonNode report = raid["realm"]!["battleReports"]![0]!;
        Assert.True((bool)report["worldFell"]!);
        (bool fallen, int active, int size) = await WithServices(async s =>
        {
            GameDb db = s.GetRequiredService<GameDb>();
            bool f = (await db.NpcRealms.SingleAsync(n => n.Id == rival)).FallenUtc is not null;
            int a = await s.GetRequiredService<NpcPoolService>().Active.CountAsync();
            return (f, a, s.GetRequiredService<GameData>().Balance.NpcGods.PoolSize);
        });
        Assert.True(fallen);
        Assert.Equal(size, active); // the pool is full again
        // The fallen world can't be raided again.
        JsonNode again = await Json(await client.PostAsJsonAsync("/api/realm/raid", new { npcId = rival, unitIds = new[] { "u1" } }));
        Assert.False((bool)again["result"]!["success"]!);
    }

    [Fact]
    public async Task RivalsWarnFirstThenRaidAPlayerWhoIsAway()
    {
        HttpClient client = await WarriorPlayer("Hestia", 10);
        await PoolWithRival(soldiers: 100_000);

        // First visit at Mortal: a warning, no raid yet.
        JsonNode first = await Json(await client.GetAsync("/api/realm"));
        Assert.Contains(first["newEntries"]!.AsArray(), e => ((string)e!["text"]!).Contains("Rival gods have noticed"));
        Assert.Empty(first["realm"]!["battleReports"]!.AsArray());

        // A month away: many realm years pass, so a raid is all but certain.
        _server.Clock.Advance(TimeSpan.FromDays(30));
        JsonNode back = await Json(await client.GetAsync("/api/realm"));

        JsonNode report = Assert.Single(back["realm"]!["battleReports"]!.AsArray())!;
        Assert.False((bool)report["youAttacked"]!);
        Assert.False((bool)report["worldFell"]!); // a player's world never falls
    }
}
