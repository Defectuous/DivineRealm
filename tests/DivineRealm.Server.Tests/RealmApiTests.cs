using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DivineRealm.Server.Auth;

namespace DivineRealm.Server.Tests;

/// <summary>End-to-end tests of the HTTP API, through a real (in-memory) server.</summary>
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

    // ---------------------------------------------------------------- Sign-in

    [Fact]
    public async Task RealmRoutesNeedASignedInPlayer()
    {
        HttpClient anonymous = _server.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/realm")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/realm/buy", new { itemId = "shrine" })).StatusCode);
    }

    [Fact]
    public async Task DevLoginGivesATokenThatIdentifiesTheAccount()
    {
        HttpClient client = await _server.SignedInClient("Zeus");

        JsonNode me = await Json(await client.GetAsync("/api/me"));

        Assert.Equal("Zeus", (string)me["displayName"]!);
        Assert.False((bool)me["hasRealm"]!);
    }

    [Theory]
    [InlineData(true, null, 8080, true)]    // no public port configured: dev sign-in as set
    [InlineData(true, 8081, 8080, true)]    // home-network port
    [InlineData(true, 8081, 8081, false)]   // public port: never
    [InlineData(false, null, 8080, false)]  // switched off
    public void DevSignInIsNeverAllowedOnThePublicPort(bool devLogin, int? publicPort, int requestPort, bool allowed)
    {
        var options = new AuthOptions { DevLogin = devLogin, PublicPort = publicPort };
        Assert.Equal(allowed, options.DevLoginAllowedOn(requestPort));
    }

    [Fact]
    public async Task ProvidersListShowsWhatIsConfigured()
    {
        JsonNode body = await Json(await _server.CreateClient().GetAsync("/auth/providers"));

        Assert.Empty(body["providers"]!.AsArray()); // no Discord/Google keys in tests
        Assert.True((bool)body["devLogin"]!);
    }

    [Theory]
    [InlineData("http://127.0.0.1:43210/callback", true)]
    [InlineData("http://localhost:43210/callback", true)]
    [InlineData("https://evil.example/steal", false)]
    [InlineData("http://127.0.0.1.evil.example/callback", false)]
    [InlineData("http://127.0.0.1:43210/callback?x=1", false)]
    [InlineData("not a url", false)]
    public void TokensAreOnlyEverSentBackToThePlayersOwnMachine(string returnUrl, bool allowed) =>
        Assert.Equal(allowed, AuthEndpoints.IsLoopback(returnUrl));

    // ---------------------------------------------------------------- Realms

    [Fact]
    public async Task CreateThenLoadTheRealm()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/realm")).StatusCode);

        JsonNode created = await CreateRealm(client, "Olympus");
        JsonNode loaded = await Json(await client.GetAsync("/api/realm"));

        Assert.Equal("Olympus", (string)created["realm"]!["name"]!);
        Assert.Equal((string)created["realm"]!["id"]!, (string)loaded["realm"]!["id"]!);
        Assert.True((bool)(await Json(await client.GetAsync("/api/me")))["hasRealm"]!);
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
    public async Task RealmTimePassesWhileThePlayerIsAway()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        await CreateRealm(client);

        // New realms start at the free fast-start speed (x10), and a season is 15 real minutes:
        // one real hour = 4 seasons × 10 = 40 seasons.
        _server.Clock.Advance(TimeSpan.FromHours(1));
        JsonNode loaded = await Json(await client.GetAsync("/api/realm"));

        Assert.Equal(40, (long)loaded["catchUp"]!["ticks"]!);
        Assert.Equal(40, (long)loaded["realm"]!["tick"]!);
        Assert.Equal(0, (long)loaded["catchUp"]!["speedCost"]!); // the fast start is free

        // Loading again right away: nothing more has passed.
        JsonNode again = await Json(await client.GetAsync("/api/realm"));
        Assert.Equal(0, (long)again["catchUp"]!["ticks"]!);
        Assert.Equal(40, (long)again["realm"]!["tick"]!);
    }

    [Fact]
    public async Task BuyingIsDoneAndSavedByTheServer()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        long coins = (long)(await CreateRealm(client))["realm"]!["coins"]!;

        JsonNode bought = await Json(await client.PostAsJsonAsync("/api/realm/buy", new { itemId = "berry_thicket", quantity = 2 }));

        Assert.True((bool)bought["result"]!["success"]!, (string?)bought["result"]!["message"]);
        Assert.False((bool)bought["result"]!["inChronicle"]!); // buying doesn't write history, so the client shows the message itself
        Assert.Equal(coins - 30, (long)bought["realm"]!["coins"]!);
        JsonNode reloaded = await Json(await client.GetAsync("/api/realm"));
        Assert.Equal(2, (int)reloaded["realm"]!["inventory"]!["cards"]!["berry_thicket"]!);
    }

    [Fact]
    public async Task PlacingACardOnTheMap()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        JsonNode created = await CreateRealm(client);
        string regionId = (string)created["realm"]!["regions"]![0]!["id"]!; // region 0 is always grassland

        await client.PostAsJsonAsync("/api/realm/buy", new { itemId = "berry_thicket" });
        JsonNode placed = await Json(await client.PostAsJsonAsync("/api/realm/place", new { itemId = "berry_thicket", targetId = regionId }));

        Assert.True((bool)placed["result"]!["success"]!, (string?)placed["result"]!["message"]);
        JsonNode building = placed["realm"]!["buildings"]!.AsArray().Single()!;
        Assert.Equal("berry_thicket", (string)building["buildingId"]!);
    }

    [Fact]
    public async Task RefusedActionsExplainWhyAndChangeNothing()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        long coins = (long)(await CreateRealm(client))["realm"]!["coins"]!;

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/realm/buy", new { itemId = "world_tree" }); // locked and far too expensive
        JsonNode body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((bool)body["result"]!["success"]!);
        Assert.False(string.IsNullOrWhiteSpace((string?)body["result"]!["message"]));
        Assert.Equal(coins, (long)(await Json(await client.GetAsync("/api/realm")))["realm"]!["coins"]!);
    }

    [Fact]
    public async Task PlayersOnlySeeTheirOwnRealm()
    {
        HttpClient zeus = await _server.SignedInClient("Zeus");
        HttpClient hera = await _server.SignedInClient("Hera");
        await CreateRealm(zeus, "Olympus");

        Assert.Equal(HttpStatusCode.NotFound, (await hera.GetAsync("/api/realm")).StatusCode);
        await CreateRealm(hera, "Argos");

        Assert.Equal("Olympus", (string)(await Json(await zeus.GetAsync("/api/realm")))["realm"]!["name"]!);
        Assert.Equal("Argos", (string)(await Json(await hera.GetAsync("/api/realm")))["realm"]!["name"]!);
    }

    [Fact]
    public async Task SpeedsAboveTheFreeStartAreLockedForANewRealm()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        await CreateRealm(client);

        // x50 unlocks at a later age, so the server refuses it and the free x10 keeps running.
        JsonNode set = await Json(await client.PostAsJsonAsync("/api/realm/speed", new { multiplier = 50 }));
        Assert.False((bool)set["result"]!["success"]!);
        Assert.Contains("unlocks", (string?)set["result"]!["message"]);

        _server.Clock.Advance(TimeSpan.FromMinutes(30)); // 2 seasons × 10 = 20 seasons
        JsonNode loaded = await Json(await client.GetAsync("/api/realm"));

        Assert.Equal(20, (long)loaded["catchUp"]!["ticks"]!);
        Assert.Equal(0, (long)loaded["catchUp"]!["speedCost"]!); // the free start costs nothing
        Assert.Equal(10, (int)loaded["realm"]!["speedMultiplier"]!);
    }
}
