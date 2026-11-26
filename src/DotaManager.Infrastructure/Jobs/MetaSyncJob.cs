using DotaManager.Application.Meta;
using DotaManager.Meta;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DotaManager.Infrastructure.Jobs;

public enum MetaSyncAction { None, SeedLoaded, FullSync, LightRefresh }

/// <summary>Decide e executa uma rodada de sincronização (seção 3.5). Separado do job para ser testável.</summary>
public sealed class MetaSyncCoordinator(
    IMetaSnapshotStore store,
    MetaSyncService sync,
    TimeProvider time,
    ILogger<MetaSyncCoordinator> log)
{
    public static readonly TimeSpan LightRefreshInterval = TimeSpan.FromDays(7);

    public async Task<MetaSyncAction> RunOnceAsync(CancellationToken ct = default)
    {
        var latest = await store.GetLatestAsync(ct);
        var patch = await sync.GetCurrentPatchAsync(ct);

        if (latest is null || latest.Patch != patch.Name)
        {
            var result = await sync.FullSyncAsync(latest, ct: ct);
            await store.AddAsync(result.Snapshot, ct);
            if (result.Report is { } report)
                log.LogInformation("{Headline}\n{Body}", report.Headline(), report.Body()); // vira notícia no inbox na Fase 3
            return MetaSyncAction.FullSync;
        }

        if (time.GetUtcNow() - latest.CreatedAt >= LightRefreshInterval)
        {
            await store.AddAsync(await sync.LightRefreshAsync(latest, ct), ct);
            return MetaSyncAction.LightRefresh;
        }

        return MetaSyncAction.None;
    }

    /// <summary>Próxima execução: todo dia às 05:00 UTC.</summary>
    public static DateTimeOffset NextRun(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var today = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 5, 0, 0, TimeSpan.Zero);
        return utc < today ? today : today.AddDays(1);
    }
}

/// <summary>Job diário às 05:00 UTC que mantém o MetaSnapshot atualizado.</summary>
public sealed class MetaSyncJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<MetaSyncJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var next = MetaSyncCoordinator.NextRun(time.GetUtcNow());
            log.LogInformation("Próxima sincronização do meta: {Next:u}", next);
            try
            {
                await Task.Delay(next - time.GetUtcNow(), time, stoppingToken);
                using var scope = scopes.CreateScope();
                var action = await scope.ServiceProvider.GetRequiredService<MetaSyncCoordinator>().RunOnceAsync(stoppingToken);
                log.LogInformation("Sincronização do meta: {Action}", action);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Falha de rede não derruba o jogo: segue com o snapshot que já existe.
                log.LogError(ex, "Sincronização do meta falhou; tentando de novo no próximo ciclo");
            }
        }
    }
}
