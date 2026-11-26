using DotaManager.Domain.Meta;
using DotaManager.Meta.Calculation;
using DotaManager.Meta.OpenDota;
using Microsoft.Extensions.Logging;

namespace DotaManager.Meta;

public sealed record MetaSyncOptions
{
    /// <summary>Máximo de partidas pro baixadas por patch via explorer.</summary>
    public int MaxMatchesPerPatch { get; init; } = 3000;
}

public sealed record MetaSyncResult(MetaSnapshot Snapshot, PatchReport? Report, int Requests);

/// <summary>
/// Sincronização completa (seção 3.5): ~130 chamadas (1 heroStats + 1 por herói em matchups + explorer).
/// </summary>
public sealed class MetaSyncService(IOpenDotaClient client, TimeProvider time, ILogger<MetaSyncService> log)
{
    public async Task<PatchDto> GetCurrentPatchAsync(CancellationToken ct = default)
    {
        var patches = await client.GetPatchesAsync(ct);
        return patches.OrderBy(p => p.Id).Last();
    }

    /// <param name="previous">Snapshot do patch anterior, se houver no banco. Se null, é calculado do explorer.</param>
    public async Task<MetaSyncResult> FullSyncAsync(MetaSnapshot? previous, MetaSyncOptions? options = null, CancellationToken ct = default)
    {
        options ??= new MetaSyncOptions();
        var patches = (await client.GetPatchesAsync(ct)).OrderBy(p => p.Id).ToList();
        var current = patches[^1];
        var prevPatch = patches.Count > 1 ? patches[^2] : null;
        var requests = 1;

        log.LogInformation("Sincronizando meta do patch {Patch}", current.Name);
        var stats = await client.GetHeroStatsAsync(ct); requests++;

        var matchups = new Dictionary<int, IReadOnlyList<HeroMatchupDto>>();
        foreach (var hero in stats)
        {
            matchups[hero.Id] = await client.GetMatchupsAsync(hero.Id, ct); requests++;
            if (matchups.Count % 20 == 0) log.LogInformation("Matchups: {N}/{Total}", matchups.Count, stats.Count);
        }

        var count = await client.CountProMatchesAsync(current.Name, ct); requests++;
        var rows = await client.GetProPlayerRowsAsync(current.Name, options.MaxMatchesPerPatch, ct);
        requests += Math.Max(1, (int)Math.Ceiling(ProMatchAnalyzer.MatchCount(rows) / 500.0));
        log.LogInformation("Patch {Patch}: {Count} partidas pro, {Rows} linhas baixadas", current.Name, count, rows.Count);

        var now = time.GetUtcNow();
        var snapshot = MetaSnapshotBuilder.Build(new MetaInputs(current.Name, stats, matchups, rows, count), now);
        var weight = SnapshotBlender.WeightFor(count);

        // Só um snapshot anterior gravado de verdade gera notícia de patch: o sintetizado abaixo usa o mesmo heroStats.
        var previousIsReal = previous is not null;
        if (weight < 1 && previous is null && prevPatch is not null)
        {
            log.LogInformation("Amostra pequena (peso {W:0.00}); calculando o patch anterior {Prev}", weight, prevPatch.Name);
            var prevCount = await client.CountProMatchesAsync(prevPatch.Name, ct); requests++;
            var prevRows = await client.GetProPlayerRowsAsync(prevPatch.Name, options.MaxMatchesPerPatch, ct);
            requests += Math.Max(1, (int)Math.Ceiling(ProMatchAnalyzer.MatchCount(prevRows) / 500.0));
            previous = MetaSnapshotBuilder.Build(new MetaInputs(prevPatch.Name, stats, matchups, prevRows, prevCount), now);
        }

        PatchReport? report = null;
        if (previous is not null)
        {
            if (weight < 1) snapshot = SnapshotBlender.Blend(previous, snapshot, weight);
            if (previousIsReal && previous.Patch != snapshot.Patch) report = PatchReport.Compare(previous, snapshot);
        }

        log.LogInformation("Snapshot {Patch} pronto: {Heroes} heróis, {Pairs} pares, peso {W:0.00}, {Req} requisições",
            snapshot.Patch, snapshot.Heroes.Count, snapshot.Pairs.Count, snapshot.BlendWeight, requests);
        return new MetaSyncResult(snapshot, report, requests);
    }

    /// <summary>Atualização leve do mesmo patch: só heroStats (1 chamada).</summary>
    public async Task<MetaSnapshot> LightRefreshAsync(MetaSnapshot current, CancellationToken ct = default)
    {
        var stats = await client.GetHeroStatsAsync(ct);
        return MetaSnapshotBuilder.RefreshHeroPower(current, stats, time.GetUtcNow());
    }
}
