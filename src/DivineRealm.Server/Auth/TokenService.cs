using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace DivineRealm.Server.Auth;

/// <summary>Settings for the game's own access tokens (from the "Jwt" config section).</summary>
public sealed class JwtSettings
{
    public string Issuer { get; set; } = "DivineRealm";
    public string Audience { get; set; } = "DivineRealm.Client";

    /// <summary>Secret signing key, at least 32 characters. Never commit the production one.</summary>
    public string Key { get; set; } = "";

    public int LifetimeDays { get; set; } = 30;

    public SymmetricSecurityKey SigningKey() => new(Encoding.UTF8.GetBytes(Key));
}

/// <summary>
/// Issues the game's access tokens. After a player signs in with Discord or Google, the
/// server hands the client one of these (a JWT: a signed, tamper-proof note saying "this is
/// account X until date Y"). The client sends it with every request.
/// </summary>
// Token lifetimes are real-world time, so this uses the system clock, not the game's TimeProvider
// (which tests replace with a fake one; tokens stamped with fake time would be rejected).
public sealed class TokenService(JwtSettings settings)
{
    public const string AccountIdClaim = "sub";
    public const string NameClaim = "name";

    public string CreateToken(Guid accountId, string displayName)
    {
        DateTime now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddDays(settings.LifetimeDays),
            SigningCredentials = new SigningCredentials(settings.SigningKey(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [AccountIdClaim] = accountId.ToString(),
                [NameClaim] = displayName,
            },
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>The account id in a validated request's token.</summary>
    public static Guid AccountId(ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(AccountIdClaim) ?? throw new InvalidOperationException("Token has no account id."));
}
