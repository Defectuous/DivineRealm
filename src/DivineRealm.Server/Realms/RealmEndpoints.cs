using System.Security.Claims;
using DivineRealm.Server.Auth;
using DivineRealm.Server.Npcs;
using DivineRealm.Sim.Actions;

namespace DivineRealm.Server.Realms;

/// <summary>
/// The realm API. Every route needs a signed-in player and only ever touches that
/// player's own realm (the account id comes from their token, never from the request).
///
///   GET  /api/realm              the realm, simulated up to now
///   POST /api/realm              create it  { "name": "Elysium" }
///   POST /api/realm/buy          { "itemId": "shrine", "quantity": 1 }
///   POST /api/realm/place        { "itemId": "shrine", "targetId": "r2" }
///   POST /api/realm/sell         { "id": "dew", "quantity": 3 }
///   POST /api/realm/ascend       { "settlementId": "s1" }
///   POST /api/realm/command      { "commandId": "focus_farming", "targetId": "s1" }
///   POST /api/realm/speed        { "multiplier": 2 }
///   POST /api/realm/formation    { "unitId": "u1", "formationId": "wedge" }
///   POST /api/realm/raid         { "npcId": "...", "unitIds": ["u1", "u2"] }   attack an NPC god
///   GET  /api/rivals             the NPC gods in the public pool, as scouts see them
///
/// A refused action (not enough coins, wrong biome, ...) still answers 200, with
/// result.success = false and the reason in result.message.
/// There's deliberately no "advance years" here: that sandbox tool would be cheating online.
/// </summary>
public static class RealmEndpoints
{
    public static void MapRealmEndpoints(this WebApplication app)
    {
        // A route group: every route below shares the prefix and the sign-in requirement.
        RouteGroupBuilder realm = app.MapGroup("/api/realm").RequireAuthorization();

        realm.MapGet("", async (ClaimsPrincipal user, RealmService service) =>
            await service.GetAsync(TokenService.AccountId(user)) is { } envelope
                ? Results.Ok(envelope)
                : Results.NotFound(new { error = "You have no realm yet. Create one first." }));

        realm.MapPost("", async (CreateRealmRequest request, ClaimsPrincipal user, RealmService service) =>
        {
            string name = (request.Name ?? "").Trim();
            if (name.Length is < 1 or > 40) return Results.BadRequest(new { error = "Realm name must be 1-40 characters." });

            return await service.CreateAsync(TokenService.AccountId(user), name) is { } envelope
                ? Results.Created("/api/realm", envelope)
                : Results.Conflict(new { error = "You already have a realm." });
        });

        // Each action is one line: which GodActions call to run with the request's fields.
        MapAction<BuyRequest>(realm, "buy", (r, d, q) => GodActions.Buy(r, d, q.ItemId, q.Quantity ?? 1));
        MapAction<PlaceRequest>(realm, "place", (r, d, q) => GodActions.Place(r, d, q.ItemId, q.TargetId));
        MapAction<SellRequest>(realm, "sell", (r, d, q) => GodActions.Sell(r, d, q.Id, q.Quantity ?? 1));
        MapAction<AscendRequest>(realm, "ascend", (r, d, q) => GodActions.Ascend(r, d, q.SettlementId));
        MapAction<CommandRequest>(realm, "command", (r, d, q) => GodActions.IssueCommand(r, d, q.CommandId, q.TargetId));
        MapAction<SpeedRequest>(realm, "speed", (r, d, q) => GodActions.SetSpeed(r, d, q.Multiplier));
        MapAction<FormationRequest>(realm, "formation", (r, d, q) => GodActions.SetFormation(r, d, q.UnitId, q.FormationId));

        realm.MapPost("/raid", async (RaidRequest request, ClaimsPrincipal user, RealmService service) =>
            await service.RaidAsync(TokenService.AccountId(user), request.NpcId, request.UnitIds ?? []) is { } envelope
                ? Results.Ok(envelope)
                : Results.NotFound(new { error = "You have no realm yet. Create one first." }));

        app.MapGet("/api/rivals", async (NpcPoolService pool) => Results.Ok(await pool.ListAsync()))
            .RequireAuthorization();
    }

    // C# vs Python: <TRequest> makes this a generic method, so one helper serves every
    // request type. Like a function annotated with a TypeVar in Python.
    private static void MapAction<TRequest>(
        RouteGroupBuilder group, string name,
        Func<Sim.Models.Realm, Sim.Definitions.GameData, TRequest, ActionResult> run)
    {
        group.MapPost($"/{name}", async (TRequest request, ClaimsPrincipal user, RealmService service) =>
            await service.ActAsync(TokenService.AccountId(user), (realm, data) => run(realm, data, request)) is { } envelope
                ? Results.Ok(envelope)
                : Results.NotFound(new { error = "You have no realm yet. Create one first." }));
    }
}

// Request bodies. C# records give each a constructor and JSON mapping for free.
public sealed record CreateRealmRequest(string? Name);
public sealed record BuyRequest(string ItemId, int? Quantity);
public sealed record PlaceRequest(string ItemId, string TargetId);
public sealed record SellRequest(string Id, long? Quantity);
public sealed record AscendRequest(string SettlementId);
public sealed record CommandRequest(string CommandId, string? TargetId);
public sealed record SpeedRequest(int Multiplier);
public sealed record FormationRequest(string UnitId, string FormationId);
public sealed record RaidRequest(Guid NpcId, List<string>? UnitIds);
