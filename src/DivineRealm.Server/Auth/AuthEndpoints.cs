using System.Security.Claims;
using DivineRealm.Server.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace DivineRealm.Server.Auth;

/// <summary>
/// Sign-in. The game client is a desktop app, so it uses the standard "loopback" flow:
///   1. The client starts a tiny web listener on http://127.0.0.1:PORT/ and opens the
///      player's browser at  GET /auth/login/discord?returnUrl=http://127.0.0.1:PORT/callback
///   2. The browser goes through Discord's (or Google's) sign-in page.
///   3. The provider sends the browser back to us; /auth/complete finds or creates the
///      account and redirects the browser to returnUrl?token=..., where the client picks
///      up its game token.
/// For development and tests, POST /auth/dev signs in by name without any provider.
/// </summary>
public static class AuthEndpoints
{
    /// <summary>The cookie scheme that briefly holds the provider's answer between steps 2 and 3.</summary>
    public const string ExternalScheme = "External";

    // C# vs Python: an "extension method" (note `this` on the first parameter) lets us
    // write app.MapAuthEndpoints(), as if WebApplication had that method itself.
    public static void MapAuthEndpoints(this WebApplication app, AuthOptions options)
    {
        // Which sign-in buttons the client should show.
        app.MapGet("/auth/providers", (HttpContext http) => new
        {
            providers = options.EnabledProviders(),
            devLogin = options.DevLoginAllowedOn(http.Connection.LocalPort),
        });

        app.MapGet("/auth/login/{provider}", (string provider, string returnUrl) =>
        {
            if (!options.EnabledProviders().Contains(provider)) return Results.NotFound(new { error = $"Sign-in with '{provider}' is not set up on this server." });
            if (!IsLoopback(returnUrl)) return Results.BadRequest(new { error = "returnUrl must be http://127.0.0.1 or http://localhost." });

            var properties = new AuthenticationProperties
            {
                RedirectUri = $"/auth/complete?returnUrl={Uri.EscapeDataString(returnUrl)}",
            };
            return Results.Challenge(properties, [provider]); // sends the browser to the provider
        });

        app.MapGet("/auth/complete", async (string returnUrl, HttpContext http, GameDb db, TokenService tokens) =>
        {
            if (!IsLoopback(returnUrl)) return Results.BadRequest(new { error = "Bad returnUrl." });

            AuthenticateResult external = await http.AuthenticateAsync(ExternalScheme);
            if (!external.Succeeded || external.Principal is null) return Results.Unauthorized();
            await http.SignOutAsync(ExternalScheme); // the provider's cookie has done its job

            // The provider's scheme name ("discord", "google") is the identity's type.
            string provider = external.Principal.Identity?.AuthenticationType ?? "unknown";
            string? key = external.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
            string name = external.Principal.FindFirstValue(ClaimTypes.Name) ?? "Nameless god";
            if (key is null) return Results.Unauthorized();

            Account account = await FindOrCreateAccount(db, provider, key, name);
            string token = tokens.CreateToken(account.Id, account.DisplayName);
            return Results.Redirect($"{returnUrl}?token={Uri.EscapeDataString(token)}");
        });

        // Development/test sign-in: no provider, just a name. Off unless Auth:DevLogin is
        // true, and never on the public port (see AuthOptions.PublicPort).
        app.MapPost("/auth/dev", async (DevLoginRequest request, HttpContext http, GameDb db, TokenService tokens) =>
        {
            if (!options.DevLoginAllowedOn(http.Connection.LocalPort)) return Results.NotFound();
            string name = (request.Name ?? "").Trim();
            if (name.Length is < 1 or > 40) return Results.BadRequest(new { error = "Name must be 1-40 characters." });

            Account account = await FindOrCreateAccount(db, "dev", name.ToLowerInvariant(), name);
            return Results.Ok(new LoginResponse(tokens.CreateToken(account.Id, account.DisplayName), account.Id, account.DisplayName));
        });

        // Who am I? Handy for the client to check its token still works.
        app.MapGet("/api/me", async (ClaimsPrincipal user, GameDb db) =>
        {
            Guid id = TokenService.AccountId(user);
            Account? account = await db.Accounts.FindAsync(id);
            if (account is null) return Results.Unauthorized();
            bool hasRealm = await db.Realms.AnyAsync(r => r.AccountId == id);
            return Results.Ok(new { accountId = account.Id, displayName = account.DisplayName, hasRealm });
        }).RequireAuthorization();
    }

    /// <summary>
    /// Only the player's own machine may receive a token. Without this check, a link like
    /// /auth/login/discord?returnUrl=https://evil.example would hand the token to anyone.
    /// </summary>
    public static bool IsLoopback(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && uri.Scheme == Uri.UriSchemeHttp
        && (uri.Host == "127.0.0.1" || uri.Host == "localhost")
        && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    private static async Task<Account> FindOrCreateAccount(GameDb db, string provider, string key, string name)
    {
        ExternalLogin? login = await db.ExternalLogins.Include(l => l.Account)
            .SingleOrDefaultAsync(l => l.Provider == provider && l.ProviderKey == key);
        if (login?.Account is { } existing) return existing;

        var account = new Account
        {
            Id = Guid.NewGuid(),
            DisplayName = name.Length > 64 ? name[..64] : name,
            CreatedUtc = DateTime.UtcNow,
        };
        account.Logins.Add(new ExternalLogin { Provider = provider, ProviderKey = key });
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account;
    }
}

public sealed record DevLoginRequest(string? Name);
public sealed record LoginResponse(string Token, Guid AccountId, string DisplayName);

/// <summary>The "Auth" config section: which sign-in methods are on.</summary>
public sealed class AuthOptions
{
    public bool DevLogin { get; set; }

    /// <summary>
    /// The port that faces the internet, if any. The hosted server listens on two ports:
    /// one for the home network (dev sign-in allowed when DevLogin is on) and this one,
    /// which only the public HTTPS proxy connects to, where dev sign-in is never allowed.
    /// Anyone could type someone else's name into a dev sign-in.
    /// </summary>
    public int? PublicPort { get; set; }

    /// <summary>Whether the name-only dev sign-in is allowed for a request that came in on this port.</summary>
    public bool DevLoginAllowedOn(int localPort) => DevLogin && localPort != PublicPort;
    public ProviderKeys Discord { get; set; } = new();
    public ProviderKeys Google { get; set; } = new();

    /// <summary>Providers that have keys configured, by scheme name.</summary>
    public List<string> EnabledProviders()
    {
        var list = new List<string>();
        if (Discord.IsConfigured) list.Add("discord");
        if (Google.IsConfigured) list.Add("google");
        return list;
    }
}

/// <summary>An OAuth app's credentials, created in the provider's developer console.</summary>
public sealed class ProviderKeys
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public bool IsConfigured => ClientId.Length > 0 && ClientSecret.Length > 0;
}
