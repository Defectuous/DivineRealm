using System.Security.Claims;
using Realmforge.Server.Auth;

namespace Realmforge.Server.Realms;

/// <summary>The player's own realm: /api/realm. Every route needs a signed-in player.</summary>
public static class RealmEndpoints
{
    public static void MapRealmEndpoints(this WebApplication app)
    {
        RouteGroupBuilder realm = app.MapGroup("/api/realm").RequireAuthorization();

        // The realm, brought up to the present.
        realm.MapGet("/", async (ClaimsPrincipal user, RealmService realms) =>
            await realms.LoadAsync(TokenService.AccountId(user)) is { } view
                ? Results.Ok(view)
                : Results.NotFound(new { error = "You have no realm yet." }));

        // Create the realm (one per account).
        realm.MapPost("/", async (CreateRealmRequest request, ClaimsPrincipal user, RealmService realms) =>
        {
            string name = (request.Name ?? "").Trim();
            if (name.Length is < 1 or > 40) return Results.BadRequest(new { error = "Realm name must be 1-40 characters." });

            RealmView? view = await realms.CreateAsync(TokenService.AccountId(user), name);
            return view is null
                ? Results.Conflict(new { error = "You already have a realm." })
                : Results.Created("/api/realm", view);
        });

        // An ad boost: 10× speed for 2 hours, 6 a day.
        // TODO (ads step): only grant it once the ad network confirms the ad was watched.
        realm.MapPost("/boost", async (ClaimsPrincipal user, RealmService realms) =>
            await realms.StartBoostAsync(TokenService.AccountId(user)) switch
            {
                null => Results.NotFound(new { error = "You have no realm yet." }),
                { Started: false } => Results.Conflict(new { error = "No boosts left today. They reset at midnight UTC." }),
                { } result => Results.Ok(result.Realm),
            });
    }
}

public sealed record CreateRealmRequest(string? Name);
