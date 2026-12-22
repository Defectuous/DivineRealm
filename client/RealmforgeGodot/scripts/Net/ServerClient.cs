using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Realmforge.Sim.Zones;

namespace Realmforge.Client.Net;

/// <summary>The server said no (or isn't the server we expected). Message is fit to show the player.</summary>
public sealed class ServerException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Which sign-in buttons the server supports.</summary>
public sealed record SignInOptions(IReadOnlyList<string> Providers, bool DevLogin);

/// <summary>The signed-in player, from /api/me.</summary>
public sealed record PlayerInfo(Guid AccountId, string DisplayName, bool HasRealm);

/// <summary>
/// The realm as the server last described it (the server's RealmView). The client never
/// changes it; it asks the server and gets a new one back.
/// </summary>
public sealed record RealmSnapshot(
    string Name,
    string Rank,
    long Year,
    string Season,
    int DayOfSeason,
    double DayProgress,
    long RealmMs,
    double Faith,
    double FaithPerDay,
    int Believers,
    int Speed,
    long RealmMsPerRealMs,
    DateTime? BoostEndsUtc,
    int BoostsLeftToday,
    DateTime NextDayUtc,
    DateTime ServerTimeUtc,
    DateTime CreatedUtc);

/// <summary>
/// The server's answer for the home zone: the realm, the whole colony map, and (for an
/// order) how many things the order changed. ZoneView comes straight from Realmforge.Sim,
/// so client and server share one definition of the map.
/// </summary>
public sealed record ZoneSnapshot(RealmSnapshot Realm, ZoneView Zone, int Changed);

/// <summary>A rectangle of map tiles, corners included (X0..X1, Y0..Y1).</summary>
public readonly record struct TileRect(int X0, int Y0, int X1, int Y1);

/// <summary>
/// Thin wrapper over the game server's HTTP API. Every method is async: the request goes
/// over the network and the game keeps drawing frames while it waits.
/// C# vs Python: HttpClient is like an httpx.AsyncClient with a base URL.
/// </summary>
public sealed class ServerClient : IDisposable
{
    private readonly HttpClient _http;

    public string BaseUrl { get; }

    public ServerClient(string baseUrl, string? token = null)
    {
        BaseUrl = baseUrl.Trim().TrimEnd('/');
        _http = new HttpClient { BaseAddress = new Uri(BaseUrl + "/"), Timeout = TimeSpan.FromSeconds(20) };
        if (token is not null) SetToken(token);
    }

    public void SetToken(string token) =>
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    public async Task<SignInOptions> GetSignInOptionsAsync()
    {
        JsonNode body = await SendAsync<JsonNode>(HttpMethod.Get, "auth/providers");
        var providers = body["providers"]!.AsArray().Select(p => (string)p!).ToList();
        return new SignInOptions(providers, (bool)body["devLogin"]!);
    }

    /// <summary>Development sign-in by name. Returns the token.</summary>
    public async Task<string> DevLoginAsync(string name)
    {
        JsonNode body = await SendAsync<JsonNode>(HttpMethod.Post, "auth/dev", new { name });
        return (string)body["token"]!;
    }

    /// <summary>The browser URL that starts a Discord/Google sign-in and comes back to <paramref name="returnUrl"/>.</summary>
    public string LoginUrl(string provider, string returnUrl) =>
        $"{BaseUrl}/auth/login/{Uri.EscapeDataString(provider)}?returnUrl={Uri.EscapeDataString(returnUrl)}";

    public Task<PlayerInfo> GetMeAsync() => SendAsync<PlayerInfo>(HttpMethod.Get, "api/me");

    public Task<RealmSnapshot> GetRealmAsync() => SendAsync<RealmSnapshot>(HttpMethod.Get, "api/realm");
    public Task<RealmSnapshot> CreateRealmAsync(string name) => SendAsync<RealmSnapshot>(HttpMethod.Post, "api/realm", new { name });
    public Task<RealmSnapshot> StartBoostAsync() => SendAsync<RealmSnapshot>(HttpMethod.Post, "api/realm/boost");

    // ---- The home zone ----
    public Task<ZoneSnapshot> GetZoneAsync() => SendAsync<ZoneSnapshot>(HttpMethod.Get, "api/realm/zone");

    /// <summary>Marks (or with farm = false, clears) farmland over a rectangle of tiles.</summary>
    public Task<ZoneSnapshot> SetFarmAsync(TileRect r, bool farm) =>
        SendAsync<ZoneSnapshot>(HttpMethod.Post, "api/realm/zone/farm", new { x0 = r.X0, y0 = r.Y0, x1 = r.X1, y1 = r.Y1, farm });

    /// <summary>Places wall or bed blueprints ("wall"/"bed") over a rectangle.</summary>
    public Task<ZoneSnapshot> BuildAsync(string kind, TileRect r) =>
        SendAsync<ZoneSnapshot>(HttpMethod.Post, "api/realm/zone/build", new { kind, x0 = r.X0, y0 = r.Y0, x1 = r.X1, y1 = r.Y1 });

    /// <summary>Cancels blueprints and tears down walls and beds over a rectangle.</summary>
    public Task<ZoneSnapshot> RemoveAsync(TileRect r) =>
        SendAsync<ZoneSnapshot>(HttpMethod.Post, "api/realm/zone/remove", new { x0 = r.X0, y0 = r.Y0, x1 = r.X1, y1 = r.Y1 });

    /// <summary>Sets one believer's priority (0 = never, 1 = first ... 4 = last) for one kind of work.</summary>
    public Task<ZoneSnapshot> SetPriorityAsync(int pawnId, WorkType work, int priority) =>
        SendAsync<ZoneSnapshot>(HttpMethod.Post, $"api/realm/zone/pawns/{pawnId}/priority", new { work = work.ToString(), priority });

    /// <summary>
    /// Sends a request and reads the JSON answer as a <typeparamref name="T"/>.
    /// C# vs Python: the &lt;T&gt; makes this "generic": one method that works for any
    /// answer type, like a function annotated with a TypeVar.
    /// </summary>
    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body = null) where T : class
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ServerException($"Can't reach the server at {BaseUrl}. Is it running?");
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                try
                {
                    if (await response.Content.ReadFromJsonAsync<T>() is { } result) return result;
                }
                catch (System.Text.Json.JsonException) { /* not our server: handled below */ }
                throw new ServerException($"{BaseUrl} doesn't look like a Realmforge server.");
            }

            JsonNode? error = null;
            try { error = await response.Content.ReadFromJsonAsync<JsonNode>(); }
            catch (System.Text.Json.JsonException) { /* no JSON body */ }

            string message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Your sign-in has expired. Please sign in again.",
                _ => (string?)error?["error"] ?? $"The server answered {(int)response.StatusCode} {response.ReasonPhrase}.",
            };
            throw new ServerException(message, response.StatusCode);
        }
    }

    public void Dispose() => _http.Dispose();
}
