using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Realmforge.Server.Auth;

namespace Realmforge.Server.Tests;

/// <summary>Sign-in and accounts, tested end to end through a real (in-memory) server.</summary>
public class AuthTests : IDisposable
{
    private readonly ServerFactory _server = new();

    public void Dispose() => _server.Dispose();

    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonNode>())!;

    [Fact]
    public async Task PlayerRoutesNeedASignedInPlayer()
    {
        HttpClient anonymous = _server.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task DevLoginGivesATokenThatIdentifiesTheAccount()
    {
        HttpClient client = await _server.SignedInClient("Zeus");

        JsonNode me = await Json(await client.GetAsync("/api/me"));

        Assert.Equal("Zeus", (string)me["displayName"]!);
    }

    [Fact]
    public async Task SigningInTwiceFindsTheSameAccount()
    {
        HttpClient first = await _server.SignedInClient("Zeus");
        HttpClient second = await _server.SignedInClient("Zeus");

        string id1 = (string)(await Json(await first.GetAsync("/api/me")))["accountId"]!;
        string id2 = (string)(await Json(await second.GetAsync("/api/me")))["accountId"]!;

        Assert.Equal(id1, id2);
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
}
