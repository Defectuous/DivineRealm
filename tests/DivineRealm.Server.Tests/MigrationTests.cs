using DivineRealm.Server.Storage;
using Microsoft.EntityFrameworkCore;

namespace DivineRealm.Server.Tests;

/// <summary>Checks the PostgreSQL migrations without needing a PostgreSQL server.</summary>
public class MigrationTests
{
    [Fact]
    public void MigrationsMatchTheModel()
    {
        // Fails when GameDb's classes changed but nobody ran "dotnet ef migrations add".
        using GameDb db = new GameDbDesignFactory().CreateDbContext([]);
        Assert.False(db.Database.HasPendingModelChanges(),
            "GameDb changed without a migration. Run: dotnet ef migrations add <Name> --project src/DivineRealm.Server --output-dir Storage/Migrations");
    }

    [Fact]
    public void ThereIsAnInitialMigration()
    {
        using GameDb db = new GameDbDesignFactory().CreateDbContext([]);
        Assert.Contains(db.Database.GetMigrations(), m => m.EndsWith("_Initial"));
    }
}
