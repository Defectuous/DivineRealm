using System.Security.Claims;
using Realmforge.Server.Auth;
using Realmforge.Sim.Time;
using Realmforge.Sim.Zones;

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

        // An ad boost: 10× speed for 2 hours, 6 a day, one at a time.
        // TODO (ads step): only grant it once the ad network confirms the ad was watched.
        realm.MapPost("/boost", async (ClaimsPrincipal user, RealmService realms) =>
            await realms.StartBoostAsync(TokenService.AccountId(user)) switch
            {
                null => NoRealm(),
                { Result: BoostStart.AlreadyRunning } => Results.Conflict(new { error = "A boost is already running. The next one can start when it ends." }),
                { Result: BoostStart.NoneLeft } => Results.Conflict(new { error = "No boosts left today. They reset at midnight UTC." }),
                { } result => Results.Ok(result.Realm),
            });

        // ---- The home zone (the colony map) ----

        realm.MapGet("/zone", async (ClaimsPrincipal user, RealmService realms) =>
            await realms.LoadZoneAsync(TokenService.AccountId(user)) is { } zone ? Results.Ok(zone) : NoRealm());

        // Mark or unmark farm fields over a rectangle.
        realm.MapPost("/zone/farm", (FarmOrder order, ClaimsPrincipal user, RealmService realms) =>
            Order(realms, user, zone => ZoneActions.SetFarm(zone, order.X0, order.Y0, order.X1, order.Y1, order.Farm)));

        // Order walls or beds over a rectangle.
        realm.MapPost("/zone/build", (BuildOrder order, ClaimsPrincipal user, RealmService realms) =>
        {
            Structure? kind = order.Kind?.ToLowerInvariant() switch { "wall" => Structure.Wall, "bed" => Structure.Bed, _ => null };
            if (kind is null) return Task.FromResult(Results.BadRequest(new { error = "You can build a \"wall\" or a \"bed\"." }));
            return Order(realms, user, zone => ZoneActions.PlaceBlueprints(zone, kind.Value, order.X0, order.Y0, order.X1, order.Y1));
        });

        // Cancel blueprints and tear down walls and beds over a rectangle.
        realm.MapPost("/zone/remove", (RectOrder order, ClaimsPrincipal user, RealmService realms) =>
            Order(realms, user, zone => ZoneActions.Remove(zone, order.X0, order.Y0, order.X1, order.Y1)));

        // Set one believer's priority for one kind of work.
        realm.MapPost("/zone/pawns/{id:int}/priority", async (int id, PriorityOrder order, ClaimsPrincipal user, RealmService realms) =>
        {
            if (!Enum.TryParse(order.Work, ignoreCase: true, out WorkType work) || !Enum.IsDefined(work) || order.Priority is < 0 or > 4)
                return Results.BadRequest(new { error = "Work must be guard, build, farm, hunt, gather or haul; priority 0 to 4." });
            ZoneResponse? result = await realms.ZoneOrderAsync(TokenService.AccountId(user),
                zone => ZoneActions.SetPriority(zone, id, work, order.Priority) ? 1 : 0);
            return result switch
            {
                null => NoRealm(),
                { Changed: 0 } => Results.NotFound(new { error = "No believer with that id." }),
                _ => Results.Ok(result),
            };
        });
    }

    private static async Task<IResult> Order(RealmService realms, ClaimsPrincipal user, Func<Zone, int> order) =>
        await realms.ZoneOrderAsync(TokenService.AccountId(user), order) is { } result ? Results.Ok(result) : NoRealm();

    private static IResult NoRealm() => Results.NotFound(new { error = "You have no realm yet." });
}

public sealed record CreateRealmRequest(string? Name);
public sealed record RectOrder(int X0, int Y0, int X1, int Y1);
public sealed record FarmOrder(int X0, int Y0, int X1, int Y1, bool Farm = true);
public sealed record BuildOrder(string? Kind, int X0, int Y0, int X1, int Y1);
public sealed record PriorityOrder(string? Work, int Priority);
