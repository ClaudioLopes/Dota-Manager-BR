using DotaManager.Api;
using DotaManager.Application.Meta;
using DotaManager.Contracts;
using DotaManager.Infrastructure;
using DotaManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connection = builder.Configuration.GetConnectionString("Default") ?? "Data Source=dotamanager.db";
var dataDir = GameData.ResolveDataDir(builder.Configuration["Data:Path"], builder.Environment.ContentRootPath);
var seedPath = builder.Configuration["Meta:SeedPath"] ?? Path.Combine(dataDir, "seed-meta.json");
var syncEnabled = builder.Configuration.GetValue("Meta:SyncEnabled", true);

builder.Services.AddOpenApi();
builder.Services.AddDotaManagerInfrastructure(connection, enableMetaSyncJob: syncEnabled, openDotaApiKey: builder.Configuration["OpenDota:ApiKey"]);
builder.Services.AddDatabaseBackup(builder.Configuration["Backup:Path"], builder.Configuration.GetValue("Backup:Keep", 7));
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals);
builder.Services.AddSingleton<GameServicesHolder>();
builder.Services.AddSingleton(sp => sp.GetRequiredService<GameServicesHolder>().Game);

var app = builder.Build();

// Banco (migrations), seed do meta e contexto do jogo (constantes de /data + snapshot vigente).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
    var legacy = await db.MigrateAsync();
    if (legacy is not null) app.Logger.LogWarning("Banco antigo sem migrations copiado para {Backup} e recriado", legacy);
    var store = scope.ServiceProvider.GetRequiredService<IMetaSnapshotStore>();
    if (await SeedMetaInitializer.EnsureSeededAsync(db, store, seedPath))
        app.Logger.LogInformation("MetaSnapshot carregado do seed {Path}", seedPath);
    var snapshot = await store.GetLatestAsync() ?? throw new InvalidOperationException("Sem MetaSnapshot");
    app.Services.GetRequiredService<GameServicesHolder>().Game = new GameServices(
        app.Services.GetRequiredService<IServiceScopeFactory>(), dataDir, snapshot, await GameData.LoadAsync(dataDir, snapshot));
    app.Logger.LogInformation("Jogo pronto: patch {Patch}, dados em {Dir}", snapshot.Patch, dataDir);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseWebAssemblyDebugging();
}

// Front Blazor WebAssembly servido pela própria Api (mesma origem: sem CORS, um deploy só).
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

// Health check para o Fly.io: banco respondendo e meta carregado.
app.MapGet("/healthz", async (DotaManagerDbContext db, GameServices g, CancellationToken ct) =>
{
    await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
    return Results.Ok(new { status = "ok", patch = g.Snapshot.Patch });
});

app.MapGet("/api/meta/heroes", (GameServices g) => g.Snapshot.Heroes
    .OrderByDescending(x => x.HeroPower)
    .Select(x => new MetaHeroDto(x.HeroId, x.Name, x.ImgUrl, x.Tier.ToString(), Math.Round(x.HeroPower, 1), x.ViablePositions().ToArray())));

app.MapCareerEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
