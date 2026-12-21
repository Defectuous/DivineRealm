// DIVINE REALM game server: accounts, sign-in, and the authoritative realm simulation.
//
// Run locally:   dotnet run --project src/DivineRealm.Server
// (Development settings use a SQLite file and allow the dev sign-in; see appsettings.*.json.)
//
// C# vs Python: this is ASP.NET Core "minimal APIs", the same idea as Flask or FastAPI:
// app.MapGet("/path", handler) is like @app.get("/path"). Handler parameters are filled
// in automatically: from the URL, the JSON body, or "services" registered below
// (dependency injection, like FastAPI's Depends).

using DivineRealm.Data;
using DivineRealm.Server.Auth;
using DivineRealm.Server.Npcs;
using DivineRealm.Server.Realms;
using DivineRealm.Server.Storage;
using DivineRealm.Sim.Definitions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// ---- Settings (appsettings.json, appsettings.{Environment}.json, environment variables) ----
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtSettings>() ?? new JwtSettings();
var auth = builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key must be set to a secret of at least 32 characters (environment variable Jwt__Key).");

// ---- Services (created by the framework and handed to handlers that ask for them) ----
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton(auth);
builder.Services.AddSingleton(TimeProvider.System); // tests swap in a fake clock
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<GameData>(_ => GameDataLoader.LoadDefault()); // loaded once, shared
builder.Services.AddScoped<RealmService>(); // "scoped" = a new one per request, like the DbContext
// NPC gods: the shared pool of computer rivals, kept alive by a background worker.
builder.Services.AddSingleton(builder.Configuration.GetSection("Npc").Get<NpcOptions>() ?? new NpcOptions());
builder.Services.AddScoped<NpcPoolService>();
builder.Services.AddHostedService<NpcPoolWorker>();

string provider = builder.Configuration["Database:Provider"] ?? "Postgres";
// Database:ConnectionStringName picks a named secret instead, e.g. "HomeServer" reads
// ConnectionStrings:HomeServer from user secrets, so passwords stay out of the repo.
string connection = builder.Configuration["Database:ConnectionStringName"] is { Length: > 0 } secretName
    ? builder.Configuration.GetConnectionString(secretName)
      ?? throw new InvalidOperationException($"Connection string \"{secretName}\" is not set (dotnet user-secrets set \"ConnectionStrings:{secretName}\" ...).")
    : builder.Configuration["Database:ConnectionString"] ?? "";
builder.Services.AddDbContext<GameDb>(options =>
{
    if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase)) options.UseSqlite(connection);
    else options.UseNpgsql(connection);
});

// ---- Sign-in ----
// Requests carry our own JWT ("Authorization: Bearer <token>"). The "External" cookie only
// lives for the few seconds of a Discord/Google sign-in round trip.
var authentication = builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // keep claim names as written ("sub", "name")
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.SigningKey(),
            NameClaimType = TokenService.NameClaim,
        };
    })
    .AddCookie(AuthEndpoints.ExternalScheme, options =>
    {
        options.Cookie.Name = "dr_external";
        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
    });

if (auth.Discord.IsConfigured)
    authentication.AddDiscord("discord", options =>
    {
        options.ClientId = auth.Discord.ClientId;
        options.ClientSecret = auth.Discord.ClientSecret;
        options.CallbackPath = "/auth/callback/discord"; // register this URL with Discord
        options.SignInScheme = AuthEndpoints.ExternalScheme;
    });

if (auth.Google.IsConfigured)
    authentication.AddGoogle("google", options =>
    {
        options.ClientId = auth.Google.ClientId;
        options.ClientSecret = auth.Google.ClientSecret;
        options.CallbackPath = "/auth/callback/google"; // register this URL with Google
        options.SignInScheme = AuthEndpoints.ExternalScheme;
    });

builder.Services.AddAuthorization();

// Behind an HTTPS proxy (the public address), the proxy tells us the original scheme and
// host in X-Forwarded-* headers. Sign-in needs them to build https:// callback URLs.
// Only switch this on where a proxy really sits in front (the hosted server).
bool behindProxy = builder.Configuration.GetValue<bool>("Server:TrustForwardedHeaders");
if (behindProxy)
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
        options.KnownIPNetworks.Clear(); // the proxy reaches us through Docker's network
        options.KnownProxies.Clear();
    });

// ---- Build and route ----
WebApplication app = builder.Build();

// Create the database tables if needed. SQLite (development, tests) builds them straight
// from the model; PostgreSQL applies the migrations in Storage/Migrations.
using (IServiceScope scope = app.Services.CreateScope())
{
    GameDb db = scope.ServiceProvider.GetRequiredService<GameDb>();
    if (db.Database.IsSqlite()) db.Database.EnsureCreated();
    else db.Database.Migrate();
}

if (behindProxy) app.UseForwardedHeaders();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => "DIVINE REALM server is running.");
app.MapAuthEndpoints(auth);
app.MapRealmEndpoints();

app.Run();

// Lets the integration tests start this app in memory (WebApplicationFactory<Program>).
public partial class Program;
