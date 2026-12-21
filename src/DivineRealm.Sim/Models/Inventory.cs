namespace DivineRealm.Sim.Models;

/// <summary>
/// What the god holds outside the realm: cards bought from the shop, waiting to be
/// placed, and resources extracted from buildings (e.g. "dew"), waiting to be used or sold.
///
/// A card is identified by its shop item id; identical cards stack, so a card is
/// just an entry "item id → how many". No separate Card class is needed yet.
/// </summary>
public sealed class Inventory
{
    // C# vs Python: Dictionary<string, int> is a dict[str, int] whose key and value
    // types are fixed at compile time.
    // NOTE: a Dictionary's iteration order is not guaranteed. Any simulation logic
    // that loops over these must sort by key first, to stay deterministic.
    public Dictionary<string, int> Cards { get; init; } = [];
    public Dictionary<string, long> Resources { get; init; } = [];

    /// <summary>How many cards of this item the god holds (0 if none).</summary>
    public int CardCount(string itemId) => Cards.GetValueOrDefault(itemId);

    public void AddCards(string itemId, int count = 1)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), "Must be positive.");
        Cards[itemId] = CardCount(itemId) + count;
    }

    /// <summary>
    /// Removes cards if enough are held. Returns false and changes nothing if not.
    /// </summary>
    // The "Try" prefix is a C# convention: return bool for success instead of raising,
    // for failures that are normal ("not enough cards"), not bugs.
    public bool TryRemoveCards(string itemId, int count = 1)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), "Must be positive.");
        int held = CardCount(itemId);
        if (held < count) return false;

        if (held == count) Cards.Remove(itemId); // drop empty stacks so saves stay clean
        else Cards[itemId] = held - count;
        return true;
    }

    public long ResourceAmount(string resourceId) => Resources.GetValueOrDefault(resourceId);

    public void AddResource(string resourceId, long amount)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Must be positive.");
        Resources[resourceId] = ResourceAmount(resourceId) + amount;
    }

    public bool TryRemoveResource(string resourceId, long amount)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Must be positive.");
        long held = ResourceAmount(resourceId);
        if (held < amount) return false;

        if (held == amount) Resources.Remove(resourceId);
        else Resources[resourceId] = held - amount;
        return true;
    }
}
