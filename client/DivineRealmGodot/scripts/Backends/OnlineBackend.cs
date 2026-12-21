using System.Net;
using System.Text.Json.Nodes;
using DivineRealm.Client.Net;
using DivineRealm.Sim.Actions;
using DivineRealm.Sim.Models;
using DivineRealm.Sim.Persistence;

namespace DivineRealm.Client.Backends;

/// <summary>
/// Online play: the server owns the realm. Every load or action is a request; the reply
/// carries the whole up-to-date realm, which replaces our copy. The client never
/// simulates anything that counts.
/// </summary>
public sealed class OnlineBackend(ServerClient server) : IRealmBackend
{
    public bool IsOnline => true;
    public ServerClient Server => server;

    /// <summary>Loads the realm; null if the account doesn't have one yet.</summary>
    public async Task<BackendReply?> TryLoadAsync()
    {
        try
        {
            return Parse(await server.GetRealmAsync());
        }
        catch (ServerException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<BackendReply> LoadAsync() => Parse(await server.GetRealmAsync());

    public async Task<BackendReply> CreateAsync(string name) => Parse(await server.CreateRealmAsync(name));

    public async Task<BackendReply> ActAsync(GameAction action)
    {
        // Which endpoint, with what JSON body. `new { itemId = ... }` is an anonymous
        // object, serialized like a Python dict {"itemId": ...}.
        (string path, object body) = action switch
        {
            GameAction.Buy a => ("buy", (object)new { itemId = a.ItemId, quantity = a.Quantity }),
            GameAction.Place a => ("place", new { itemId = a.ItemId, targetId = a.TargetId }),
            GameAction.Sell a => ("sell", new { id = a.Id, quantity = a.Quantity }),
            GameAction.Ascend a => ("ascend", new { settlementId = a.SettlementId }),
            GameAction.Command a => ("command", new { commandId = a.CommandId, targetId = a.TargetId }),
            GameAction.Speed a => ("speed", new { multiplier = a.Multiplier }),
            GameAction.Formation a => ("formation", new { unitId = a.UnitId, formationId = a.FormationId }),
            _ => throw new NotSupportedException(action.ToString()),
        };
        return Parse(await server.ActAsync(path, body));
    }

    /// <summary>Turns the server's JSON envelope into a BackendReply.</summary>
    private static BackendReply Parse(JsonNode envelope)
    {
        Realm realm = RealmSerializer.FromJson(envelope["realm"]!.ToJsonString());
        JsonNode catchUp = envelope["catchUp"]!;
        JsonNode? result = envelope["result"];

        var entries = envelope["newEntries"]!.AsArray()
            .Select(e => new ChronicleEntry((long)e!["tick"]!, (string)e["text"]!))
            .ToList();

        return new BackendReply(
            realm,
            (long)catchUp["ticks"]!,
            TimeSpan.FromSeconds((double)catchUp["realSeconds"]!),
            (long)catchUp["speedCost"]!,
            (bool)catchUp["capped"]!,
            result is null ? null : new ActionResult((bool)result["success"]!, (string)result["message"]!),
            result is not null && (bool)result["inChronicle"]!,
            entries);
    }
}
