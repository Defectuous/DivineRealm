using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace DivineRealm.Client.Net;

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
        BaseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient { BaseAddress = new Uri(BaseUrl + "/"), Timeout = TimeSpan.FromSeconds(20) };
        if (token is not null) SetToken(token);
    }

    public void SetToken(string token) =>
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    public async Task<SignInOptions> GetSignInOptionsAsync()
    {
        JsonNode body = await SendAsync(HttpMethod.Get, "auth/providers");
        var providers = body["providers"]!.AsArray().Select(p => (string)p!).ToList();
        return new SignInOptions(providers, (bool)body["devLogin"]!);
    }

    /// <summary>Development sign-in by name. Returns the token.</summary>
    public async Task<string> DevLoginAsync(string name)
    {
        JsonNode body = await SendAsync(HttpMethod.Post, "auth/dev", new { name });
        return (string)body["token"]!;
    }

    /// <summary>The browser URL that starts a Discord/Google sign-in and comes back to <paramref name="returnUrl"/>.</summary>
    public string LoginUrl(string provider, string returnUrl) =>
        $"{BaseUrl}/auth/login/{Uri.EscapeDataString(provider)}?returnUrl={Uri.EscapeDataString(returnUrl)}";

    public async Task<PlayerInfo> GetMeAsync()
    {
        JsonNode body = await SendAsync(HttpMethod.Get, "api/me");
        return new PlayerInfo(Guid.Parse((string)body["accountId"]!), (string)body["displayName"]!, (bool)body["hasRealm"]!);
    }

    public Task<JsonNode> GetRealmAsync() => SendAsync(HttpMethod.Get, "api/realm");
    public Task<JsonNode> CreateRealmAsync(string name) => SendAsync(HttpMethod.Post, "api/realm", new { name });
    public Task<JsonNode> ActAsync(string action, object body) => SendAsync(HttpMethod.Post, $"api/realm/{action}", body);
    public Task<JsonNode> GetRivalsAsync() => SendAsync(HttpMethod.Get, "api/rivals");

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, object? body = null)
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
            JsonNode? json = null;
            try { json = await response.Content.ReadFromJsonAsync<JsonNode>(); }
            catch (System.Text.Json.JsonException) { /* not JSON: handled below */ }

            if (response.IsSuccessStatusCode && json is not null) return json;

            string message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Your sign-in has expired. Please sign in again.",
                _ => (string?)json?["error"] ?? $"The server answered {(int)response.StatusCode} {response.ReasonPhrase}.",
            };
            throw new ServerException(message, response.StatusCode);
        }
    }

    public void Dispose() => _http.Dispose();
}
