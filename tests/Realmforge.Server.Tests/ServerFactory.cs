using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Realmforge.Server.Tests;

/// <summary>
/// Runs the real server in memory for a test: its own SQLite database file, the dev
/// sign-in switched on, and a fake clock the test can move forward at will.
/// C# vs Python: like pytest fixtures that build a Flask/FastAPI TestClient.
/// </summary>
public sealed class ServerFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"realmforge-test-{Guid.NewGuid():N}.db");

    /// <summary>The server's clock. Advance it to make time pass on the server.</summary>
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Database:ConnectionString", $"Data Source={_dbPath}");
        builder.UseSetting("Jwt:Key", "test-key-test-key-test-key-test-key-0123456789");
        builder.UseSetting("Auth:DevLogin", "true");
        builder.UseSetting("Realm:TickWorker", "false"); // tests run the ticker themselves
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
    }

    /// <summary>An HTTP client signed in (via the dev login) as <paramref name="name"/>.</summary>
    public async Task<HttpClient> SignedInClient(string name)
    {
        HttpClient client = CreateClient();
        HttpResponseMessage response = await client.PostAsJsonAsync("/auth/dev", new { name });
        response.EnsureSuccessStatusCode();
        JsonNode body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)body["token"]!);
        return client;
    }

    /// <summary>Runs one round of the background realm tick, as the worker would.</summary>
    public async Task<int> TickDueRealms()
    {
        using IServiceScope scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Realms.RealmTicker>().TickDueRealmsAsync(200);
    }

    /// <summary>A realm's saved state, read straight from the database (no catching up).</summary>
    public Sim.RealmState StoredRealm(string realmName)
    {
        using IServiceScope scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Storage.GameDb>();
        return Sim.RealmSerializer.FromJson(db.Realms.Single(r => r.Name == realmName).StateJson);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); // release the file so it can be deleted
        try { File.Delete(_dbPath); } catch (IOException) { /* best effort */ }
    }
}
