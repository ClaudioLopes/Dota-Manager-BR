using DotaManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DotaManager.Infrastructure.Jobs;

public sealed record BackupOptions(string Directory, int Keep = 7);

/// <summary>
/// Backup diário do SQLite (DESIGN.md 9.4). VACUUM INTO gera uma cópia consistente mesmo com o banco em uso.
/// Roda na subida (se ainda não há backup do dia) e todo dia às 04:00 UTC; guarda os últimos N.
/// </summary>
public sealed class DatabaseBackupJob(IServiceScopeFactory scopes, BackupOptions options, TimeProvider time, ILogger<DatabaseBackupJob> log)
    : BackgroundService
{
    public static DateTimeOffset NextRun(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var today = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 4, 0, 0, TimeSpan.Zero);
        return utc < today ? today : today.AddDays(1);
    }

    public async Task<string> RunOnceAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(options.Directory);
        var file = Path.Combine(options.Directory, $"dotamanager-{time.GetUtcNow():yyyyMMdd-HHmmss}.db");
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
        // O destino do VACUUM INTO aceita parâmetro: o caminho vai como parâmetro, nunca concatenado no SQL.
        await db.Database.ExecuteSqlAsync($"VACUUM INTO {file}", ct);

        foreach (var old in Directory.GetFiles(options.Directory, "dotamanager-*.db").OrderByDescending(f => f).Skip(options.Keep))
            File.Delete(old);
        log.LogInformation("Backup do banco gravado em {File}", file);
        return file;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var today = $"dotamanager-{time.GetUtcNow():yyyyMMdd}";
        var hasToday = Directory.Exists(options.Directory) && Directory.GetFiles(options.Directory, today + "*.db").Length > 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!hasToday) await RunOnceAsync(stoppingToken);
                hasToday = false;
                await Task.Delay(NextRun(time.GetUtcNow()) - time.GetUtcNow(), time, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Backup do banco falhou; nova tentativa em 1 hora");
                await Task.Delay(TimeSpan.FromHours(1), time, stoppingToken);
            }
        }
    }
}
