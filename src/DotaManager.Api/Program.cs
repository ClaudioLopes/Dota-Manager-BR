using DotaManager.Application.Meta;
using DotaManager.Infrastructure;
using DotaManager.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connection = builder.Configuration.GetConnectionString("Default") ?? "Data Source=dotamanager.db";
var seedPath = builder.Configuration["Meta:SeedPath"] ?? Path.Combine(AppContext.BaseDirectory, "data", "seed-meta.json");
var syncEnabled = builder.Configuration.GetValue("Meta:SyncEnabled", true);

builder.Services.AddOpenApi();
builder.Services.AddDotaManagerInfrastructure(connection, enableMetaSyncJob: syncEnabled);

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
    var store = scope.ServiceProvider.GetRequiredService<IMetaSnapshotStore>();
    if (await SeedMetaInitializer.EnsureSeededAsync(db, store, seedPath))
        app.Logger.LogInformation("MetaSnapshot carregado do seed {Path}", seedPath);
}

if (app.Environment.IsDevelopment()) app.MapOpenApi();

// Tier list do snapshot vigente (seção 9.3).
app.MapGet("/api/meta/heroes", async (IMetaSnapshotStore store, CancellationToken ct) =>
{
    var snapshot = await store.GetLatestAsync(ct);
    if (snapshot is null) return Results.NotFound();
    return Results.Ok(new
    {
        snapshot.Patch,
        snapshot.CreatedAt,
        snapshot.BlendWeight,
        Heroes = snapshot.Heroes
            .OrderByDescending(h => h.HeroPower)
            .Select(h => new
            {
                h.HeroId, h.Name, h.ImgUrl, h.IconUrl, h.Roles,
                Tier = h.Tier.ToString(), HeroPower = Math.Round(h.HeroPower, 1),
                Curve = new { h.CurveEarly, h.CurveMid, h.CurveLate },
                Positions = h.ViablePositions(),
            }),
    });
});

app.Run();

public partial class Program;
