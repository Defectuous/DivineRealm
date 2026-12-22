using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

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
