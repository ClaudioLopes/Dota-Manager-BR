using DotaManager.Application.Meta;
using DotaManager.Infrastructure.Jobs;
using DotaManager.Infrastructure.Persistence;
using DotaManager.Meta;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DotaManager.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddDotaManagerInfrastructure(
        this IServiceCollection services, string connectionString, bool enableMetaSyncJob = true, string? openDotaApiKey = null)
    {
        services.AddDbContext<DotaManagerDbContext>(o => o.UseSqlite(connectionString));
        services.AddScoped<IMetaSnapshotStore, EfMetaSnapshotStore>();
        services.AddSingleton<DotaManager.Application.Career.ICareerStore, EfCareerStore>();
        services.AddOpenDotaMeta(o => o.ApiKey = string.IsNullOrWhiteSpace(openDotaApiKey) ? null : openDotaApiKey);
        services.AddScoped<MetaSyncCoordinator>();
        if (enableMetaSyncJob) services.AddHostedService<MetaSyncJob>();
        return services;
    }

    /// <summary>Backup diário do SQLite, se houver pasta configurada (Backup:Path).</summary>
    public static IServiceCollection AddDatabaseBackup(this IServiceCollection services, string? directory, int keep)
    {
        if (string.IsNullOrWhiteSpace(directory)) return services;
        services.AddSingleton(new BackupOptions(directory, keep));
        services.AddSingleton<DatabaseBackupJob>();
        services.AddHostedService(sp => sp.GetRequiredService<DatabaseBackupJob>());
        return services;
    }
}

/// <summary>Modo offline: se o banco não tem snapshot, carrega o seed-meta.json.</summary>
public static class SeedMetaInitializer
{
    public static async Task<bool> EnsureSeededAsync(DotaManagerDbContext db, IMetaSnapshotStore store, string seedPath, CancellationToken ct = default)
    {
        await db.MigrateAsync(ct);
        if (await store.AnyAsync(ct)) return false;
        var snapshot = await MetaSnapshotJson.LoadAsync(seedPath, ct);
        await store.AddAsync(snapshot, ct);
        return true;
    }
}
