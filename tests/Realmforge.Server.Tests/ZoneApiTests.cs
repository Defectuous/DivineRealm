using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Realmforge.Server.Tests;

/// <summary>The colony map and the player's orders, through the HTTP API.</summary>
public class ZoneApiTests : IDisposable
{
    private readonly ServerFactory _server = new();

    public void Dispose() => _server.Dispose();

    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonNode>())!;

    private async Task<HttpClient> PlayerWithRealm()
    {
        HttpClient client = await _server.SignedInClient("Zeus");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/realm", new { name = "Olympus" })).StatusCode);
        return client;
    }

    [Fact]
    public async Task ZoneRoutesNeedASignedInPlayerWithARealm()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _server.CreateClient().GetAsync("/api/realm/zone")).StatusCode);
        HttpClient noRealm = await _server.SignedInClient("Hera");
        Assert.Equal(HttpStatusCode.NotFound, (await noRealm.GetAsync("/api/realm/zone")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await noRealm.PostAsJsonAsync("/api/realm/zone/farm", new { x0 = 1, y0 = 1, x1 = 2, y1 = 2 })).StatusCode);
    }

    [Fact]
    public async Task TheZoneShowsTheColonyButNotTheFuture()
    {
        HttpClient client = await PlayerWithRealm();

        JsonNode body = await Json(await client.GetAsync("/api/realm/zone"));
        JsonNode zone = body["zone"]!;

        Assert.Equal(48, (int)zone["width"]!);
        Assert.Equal(8, zone["pawns"]!.AsArray().Count);
        Assert.Equal(480, (int)zone["food"]!);
        Assert.Equal(48 * 48, Convert.FromBase64String((string)zone["terrain"]!).Length);
        Assert.Equal("Olympus", (string)body["realm"]!["name"]!);
        // No random-generator state or raid timetable leaves the server.
        Assert.Null(zone["rng"]);
        Assert.Null(zone["nextRaidTick"]);
    }

    [Fact]
    public async Task TheColonyLivesOnTheServer()
    {
        HttpClient client = await PlayerWithRealm();

        _server.Clock.Advance(TimeSpan.FromMinutes(8)); // 2 realm days
        JsonNode zone = (await Json(await client.GetAsync("/api/realm/zone")))["zone"]!;

        Assert.Equal(2 * 720, (long)zone["tick"]!);
        Assert.NotEqual(480, (int)zone["food"]!); // eaten, and berries picked
        byte[] plants = Convert.FromBase64String((string)zone["plants"]!);
        Assert.Contains(plants, p => p == 3); // crops sown in the field
    }

    [Fact]
    public async Task OrderingWallsAndRemovingThem()
    {
        HttpClient client = await PlayerWithRealm();
        JsonNode zone = (await Json(await client.GetAsync("/api/realm/zone")))["zone"]!;
        int x = (int)zone["shrineX"]! - 5, y = (int)zone["shrineY"]! - 5;

        JsonNode built = await Json(await client.PostAsJsonAsync("/api/realm/zone/build", new { kind = "wall", x0 = x, y0 = y, x1 = x + 2, y1 = y }));
        Assert.Equal(3, (int)built["changed"]!);
        Assert.Equal(3, built["zone"]!["blueprints"]!.AsArray().Count);

        JsonNode removed = await Json(await client.PostAsJsonAsync("/api/realm/zone/remove", new { x0 = x, y0 = y, x1 = x + 2, y1 = y }));
        Assert.Equal(3, (int)removed["changed"]!);
        Assert.Empty(removed["zone"]!["blueprints"]!.AsArray());
    }

    [Fact]
    public async Task OnlyWallsAndBedsCanBeBuilt()
    {
        HttpClient client = await PlayerWithRealm();
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/realm/zone/build", new { kind = "shrine", x0 = 1, y0 = 1, x1 = 1, y1 = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MarkingAField()
    {
        HttpClient client = await PlayerWithRealm();
        JsonNode zone = (await Json(await client.GetAsync("/api/realm/zone")))["zone"]!;
        int before = Convert.FromBase64String((string)zone["farm"]!).Count(f => f == 1);

        JsonNode after = await Json(await client.PostAsJsonAsync("/api/realm/zone/farm", new { x0 = 0, y0 = 0, x1 = 47, y1 = 47, farm = false }));

        Assert.Equal(before, (int)after["changed"]!);
        Assert.DoesNotContain(Convert.FromBase64String((string)after["zone"]!["farm"]!), f => f == 1);
    }

    [Fact]
    public async Task SettingAWorkPriority()
    {
        HttpClient client = await PlayerWithRealm();
        JsonNode zone = (await Json(await client.GetAsync("/api/realm/zone")))["zone"]!;
        int id = (int)zone["pawns"]![0]!["id"]!;

        JsonNode after = await Json(await client.PostAsJsonAsync($"/api/realm/zone/pawns/{id}/priority", new { work = "hunt", priority = 1 }));

        JsonNode pawn = after["zone"]!["pawns"]!.AsArray().First(p => (int)p!["id"]! == id)!;
        Assert.Equal(1, (int)pawn["priorities"]![3]!); // WorkType.Hunt = 3
    }

    [Theory]
    [InlineData("hunt", 5)]
    [InlineData("dance", 1)]
    [InlineData("99", 1)]
    public async Task BadPrioritiesAreRefused(string work, int priority)
    {
        HttpClient client = await PlayerWithRealm();
        int id = (int)(await Json(await client.GetAsync("/api/realm/zone")))["zone"]!["pawns"]![0]!["id"]!;

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/realm/zone/pawns/{id}/priority", new { work, priority });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PrioritiesForUnknownBelieversAreRefused()
    {
        HttpClient client = await PlayerWithRealm();
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/realm/zone/pawns/9999/priority", new { work = "farm", priority = 1 });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
