using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Realmforge.Server.Storage;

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

public sealed class GameDb(DbContextOptions<GameDb> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        // One account per provider user.
        model.Entity<ExternalLogin>().HasIndex(l => new { l.Provider, l.ProviderKey }).IsUnique();
    }
}
