using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotaManager.Application.Career;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Infrastructure.Persistence;

/// <summary>
/// Uma carreira por linha, com o estado inteiro em JSON. As tabelas da seção 9.2 ficam para quando houver
/// consulta entre carreiras (multiplayer); no MVP o estado só é lido e gravado inteiro.
/// </summary>
public sealed class CareerRecord
{
    public int Id { get; set; }
    /// <summary>Chave do navegador que criou a carreira (sem login no MVP: quem tem a chave é o dono).</summary>
    public required string OwnerKey { get; set; }
    public required string Name { get; set; }
    public required string TeamName { get; set; }
    public required string Region { get; set; }
    public int Season { get; set; }
    public int Week { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public required string StateJson { get; set; }
}

public static class CareerJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Serialize(CareerState c) => JsonSerializer.Serialize(c, Options);

    public static CareerState Deserialize(string json) =>
        JsonSerializer.Deserialize<CareerState>(json, Options) ?? throw new InvalidDataException("Carreira vazia");
}

/// <summary>
/// Guarda as carreiras no SQLite com cache em memória (o estado tem centenas de jogadores: desserializar a cada
/// requisição seria lento) e uma trava por carreira, para dois comandos não se atropelarem.
/// </summary>
public sealed class EfCareerStore(IServiceScopeFactory scopes) : ICareerStore
{
    private readonly ConcurrentDictionary<int, (string Owner, CareerState Career)> _cache = new();
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _locks = new();

    public async Task<int> CreateAsync(CareerState career, string name, string ownerKey, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
        var now = DateTimeOffset.UtcNow;
        var record = new CareerRecord
        {
            OwnerKey = ownerKey, Name = name, TeamName = career.HumanTeam.Name, Region = career.HumanTeam.Region,
            Season = career.Season, Week = career.Week, CreatedAt = now, UpdatedAt = now,
            StateJson = CareerJson.Serialize(career),
        };
        db.Careers.Add(record);
        await db.SaveChangesAsync(ct);
        _cache[record.Id] = (ownerKey, career);
        return record.Id;
    }

    public async Task<IReadOnlyList<CareerSummary>> ListAsync(string ownerKey, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
        var rows = await db.Careers.AsNoTracking().Where(r => r.OwnerKey == ownerKey)
            .Select(r => new { r.Id, r.Name, r.TeamName, r.Region, r.Season, r.Week, r.UpdatedAt })
            .ToListAsync(ct);
        return rows.OrderByDescending(r => r.UpdatedAt)
            .Select(r => new CareerSummary(r.Id, r.Name, r.TeamName, r.Region, r.Season, r.Week, r.UpdatedAt)).ToList();
    }

    public async Task<T> UseAsync<T>(int id, string ownerKey, Func<CareerState, T> action, bool save, CancellationToken ct = default)
    {
        var gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
            if (!_cache.TryGetValue(id, out var entry))
            {
                var row = await db.Careers.Where(r => r.Id == id).Select(r => new { r.OwnerKey, r.StateJson }).FirstOrDefaultAsync(ct)
                          ?? throw new KeyNotFoundException($"Carreira {id} não existe");
                entry = (row.OwnerKey, CareerJson.Deserialize(row.StateJson));
                _cache[id] = entry;
            }
            // Carreira de outro navegador: responde como se não existisse.
            if (entry.Owner != ownerKey) throw new KeyNotFoundException($"Carreira {id} não existe");

            var career = entry.Career;
            var result = action(career);
            if (save)
            {
                var record = await db.Careers.FirstAsync(r => r.Id == id, ct);
                record.StateJson = CareerJson.Serialize(career);
                record.Season = career.Season;
                record.Week = career.Week;
                record.TeamName = career.HumanTeam.Name;
                record.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            return result;
        }
        catch (Exception ex) when (ex is not KeyNotFoundException)
        {
            // Estado em memória pode ter ficado pela metade: na próxima vez, recarrega do banco.
            _cache.TryRemove(id, out _);
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<int> ReassignAsync(string fromOwner, string toOwner, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
        var rows = await db.Careers.Where(r => r.OwnerKey == fromOwner).ToListAsync(ct);
        foreach (var r in rows)
        {
            r.OwnerKey = toOwner;
            // O cache guarda o dono: atualiza para a checagem de UseAsync valer na hora.
            if (_cache.TryGetValue(r.Id, out var entry)) _cache[r.Id] = (toOwner, entry.Career);
        }
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    public async Task<bool> DeleteAsync(int id, string ownerKey, CancellationToken ct = default)
    {
        var gate = _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
            var deleted = await db.Careers.Where(r => r.Id == id && r.OwnerKey == ownerKey).ExecuteDeleteAsync(ct);
            if (deleted > 0) _cache.TryRemove(id, out _);
            return deleted > 0;
        }
        finally
        {
            gate.Release();
        }
    }
}
