using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace DivineRealm.Server.Storage;

// C# vs Python: Entity Framework Core (EF Core) is an ORM, like SQLAlchemy or Django's
// models. Each class below becomes a table, each property a column, and the DbContext
// (GameDb) is the session you query and save through.

/// <summary>A player. They sign in through one or more external logins (Discord, Google, ...).</summary>
public sealed class Account
{
    public Guid Id { get; set; }

    [MaxLength(64)]
    public required string DisplayName { get; set; }

    public DateTime CreatedUtc { get; set; }

    public List<ExternalLogin> Logins { get; set; } = [];
}

/// <summary>
/// "Discord user 1234 is account X". The provider's user id never changes, unlike names
/// and emails, so it's what identifies the player.
/// </summary>
public sealed class ExternalLogin
{
    public int Id { get; set; }

    [MaxLength(32)]
    public required string Provider { get; set; }      // "discord", "google", "dev"

    [MaxLength(128)]
    public required string ProviderKey { get; set; }   // the provider's id for this user

    public Guid AccountId { get; set; }
    public Account? Account { get; set; }
}

/// <summary>
/// A player's realm. The whole simulation state is stored as one JSON document (the same
/// format as a local save), so the database never needs to know the game's inner shape.
/// </summary>
public sealed class RealmRecord
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }

    [MaxLength(64)]
    public required string Name { get; set; }

    /// <summary>The realm as JSON (RealmSerializer). Large text: "text" in PostgreSQL.</summary>
    public required string StateJson { get; set; }

    public DateTime UpdatedUtc { get; set; }

    /// <summary>
    /// Bumped on every save. If two requests load the same realm and both try to save,
    /// the second one fails instead of silently overwriting the first ("optimistic
    /// concurrency"), and the service retries it on fresh data.
    /// </summary>
    [ConcurrencyCheck]
    public int Version { get; set; }

    /// <summary>When an NPC god last raided this realm (or when raids became possible, so the
    /// first one waits a while). Null: the realm is still too young to be raided.</summary>
    public DateTime? LastRaidedUtc { get; set; }
}

/// <summary>
/// An NPC god's realm, shared by every player (the public pool). Like a player's realm it's
/// stored as one JSON document; the extra columns are copies of a few numbers, kept so the
/// rivals list and raid matchmaking don't have to load every world.
/// </summary>
public sealed class NpcRealmRecord
{
    public Guid Id { get; set; }

    [MaxLength(96)]
    public required string Name { get; set; }        // with title: "Vashkor the Iron"

    public required string StateJson { get; set; }

    /// <summary>(int)CivStage of its most advanced settlement.</summary>
    public int Stage { get; set; }
    public double AttackPower { get; set; }          // its whole army
    public double DefencePower { get; set; }         // its main region, as a raider would meet it
    public int Soldiers { get; set; }
    public double Aggression { get; set; }

    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }

    /// <summary>Set when a player conquered this world; it then leaves the pool.</summary>
    public DateTime? FallenUtc { get; set; }
    public Guid? FallenToAccountId { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; }
}

public sealed class GameDb(DbContextOptions<GameDb> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();
    public DbSet<RealmRecord> Realms => Set<RealmRecord>();
    public DbSet<NpcRealmRecord> NpcRealms => Set<NpcRealmRecord>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        // One account per provider user, and one realm per account (for now).
        model.Entity<ExternalLogin>().HasIndex(l => new { l.Provider, l.ProviderKey }).IsUnique();
        model.Entity<RealmRecord>().HasIndex(r => r.AccountId).IsUnique();
        model.Entity<RealmRecord>().HasOne<Account>().WithMany().HasForeignKey(r => r.AccountId);
        model.Entity<NpcRealmRecord>().HasIndex(n => n.FallenUtc); // "the active pool" = FallenUtc is null
    }
}
