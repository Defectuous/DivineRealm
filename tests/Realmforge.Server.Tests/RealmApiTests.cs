using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Realmforge.Server.Tests;

/// <summary>The player's realm, end to end through the HTTP API.</summary>
public class RealmApiTests : IDisposable
{
    private readonly ServerFactory _server = new();

    public void Dispose() => _server.Dispose();

    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonNode>())!;

    private static async Task<JsonNode> CreateRealm(HttpClient client, string name = "Elysium")
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/realm", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Json(response);
    }

    [Fact]
    public async Task RealmRoutesNeedASignedInPlayer()
    {
        HttpClient anonymous = _server.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/realm")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/realm", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/realm/boost", null)).StatusCode);
    }

    [Fact]
    public async Task CreateThenLoadTheRealm()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/realm")).StatusCode);
        Assert.False((bool)(await Json(await client.GetAsync("/api/me")))["hasRealm"]!);

        JsonNode created = await CreateRealm(client, "Olympus");

        Assert.Equal("Olympus", (string)created["name"]!);
        Assert.Equal("G", (string)created["rank"]!);
        Assert.Equal(1, (long)created["year"]!);
        Assert.Equal("Spring", (string)created["season"]!);
        Assert.Equal(1, (int)created["dayOfSeason"]!);
        Assert.Equal(8, (int)created["believers"]!);
        Assert.Equal(0, (double)created["faith"]!);
        Assert.Equal(1, (int)created["speed"]!);
        Assert.Equal(6, (int)created["boostsLeftToday"]!);
        Assert.True((bool)(await Json(await client.GetAsync("/api/me")))["hasRealm"]!);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("This realm name is far too long to be accepted ok")]
    public async Task RealmNamesMustBeSensible(string name)
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/realm", new { name })).StatusCode);
    }

    [Fact]
    public async Task OnlyOneRealmPerAccount()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        await CreateRealm(client);

        HttpResponseMessage second = await client.PostAsJsonAsync("/api/realm", new { name = "Another" });

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task EachPlayerSeesOnlyTheirOwnRealm()
    {
        await CreateRealm(await _server.SignedInClient("Zeus"), "Olympus");
        HttpClient hera = await _server.SignedInClient("Hera");

        Assert.Equal(HttpStatusCode.NotFound, (await hera.GetAsync("/api/realm")).StatusCode);
    }

    [Fact]
    public async Task RealmTimePassesOnTheServer()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        await CreateRealm(client);

        // One real hour = 15 realm days (a realm day is 4 real minutes).
        _server.Clock.Advance(TimeSpan.FromHours(1));
        JsonNode realm = await Json(await client.GetAsync("/api/realm"));

        Assert.Equal(1, (long)realm["year"]!);
        Assert.Equal("Spring", (string)realm["season"]!);
        Assert.Equal(16, (int)realm["dayOfSeason"]!);
        Assert.Equal(8 * 15, (double)realm["faith"]!);
    }

    [Fact]
    public async Task TheTickerKeepsRealmsRunningWhileTheirOwnersAreAway()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        await CreateRealm(client, "Olympus");

        // Not yet due: the first day ends 4 real minutes after birth.
        _server.Clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(0, await _server.TickDueRealms());

        _server.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await _server.TickDueRealms());
        Assert.Equal(8, _server.StoredRealm("Olympus").Faith); // one day's faith, saved

        // Ticked: not due again until the next day ends.
        Assert.Equal(0, await _server.TickDueRealms());
    }

    [Fact]
    public async Task ABoostSpeedsTimeUpAndCountsDown()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        await CreateRealm(client);

        JsonNode boosted = await Json(await client.PostAsync("/api/realm/boost", null));
        Assert.Equal(10, (int)boosted["speed"]!);
        Assert.Equal(3600, (long)boosted["realmMsPerRealMs"]!);
        Assert.Equal(5, (int)boosted["boostsLeftToday"]!);

        // 12 real minutes at 10× = 30 realm days: Spring day 31.
        _server.Clock.Advance(TimeSpan.FromMinutes(12));
        JsonNode after = await Json(await client.GetAsync("/api/realm"));
        Assert.Equal("Spring", (string)after["season"]!);
        Assert.Equal(31, (int)after["dayOfSeason"]!);
        Assert.Equal(10, (int)after["speed"]!); // still boosted
    }

    [Fact]
    public async Task OnlyOneBoostAtATime()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        await CreateRealm(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/realm/boost", null)).StatusCode);

        HttpResponseMessage second = await client.PostAsync("/api/realm/boost", null);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("already", (string)(await Json(second))["error"]!);
    }

    [Fact]
    public async Task BoostNeedsARealm()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/realm/boost", null)).StatusCode);
    }
}
