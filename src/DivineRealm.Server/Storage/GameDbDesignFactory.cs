using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DivineRealm.Server.Storage;

/// <summary>
/// Used only by the "dotnet ef" tool when it creates migrations: it builds a GameDb for
/// PostgreSQL without starting the server. Creating a migration compares the C# model
/// with the last migration; it never connects, so the connection string is a placeholder.
///
/// Create a migration after changing GameDb's classes:
///   dotnet ef migrations add SomeName --project src/DivineRealm.Server --output-dir Storage/Migrations
/// The server applies new migrations itself when it starts on PostgreSQL.
/// </summary>
public sealed class GameDbDesignFactory : IDesignTimeDbContextFactory<GameDb>
{
    public GameDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<GameDb>()
            .UseNpgsql("Host=localhost;Database=divinerealm_design")
            .Options);
}
