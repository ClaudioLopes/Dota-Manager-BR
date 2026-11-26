using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace DotaManager.Meta.OpenDota;

/// <summary>
/// Cliente HTTP do OpenDota. Retry com backoff vem do resilience handler registrado no DI
/// (ver <see cref="MetaServiceCollectionExtensions"/>); aqui só garantimos 1 requisição por intervalo.
/// </summary>
public sealed class OpenDotaClient(HttpClient http, IOptions<OpenDotaOptions> options, TimeProvider time) : IOpenDotaClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly OpenDotaOptions _opt = options.Value;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;
    private TimeSpan _nextInterval = TimeSpan.Zero;

    public int RequestCount { get; private set; }

    public async Task<IReadOnlyList<PatchDto>> GetPatchesAsync(CancellationToken ct = default) =>
        await GetAsync<List<PatchDto>>("constants/patch", ct);

    public async Task<IReadOnlyList<HeroStatDto>> GetHeroStatsAsync(CancellationToken ct = default) =>
        await GetAsync<List<HeroStatDto>>("heroStats", ct);

    public async Task<IReadOnlyList<HeroMatchupDto>> GetMatchupsAsync(int heroId, CancellationToken ct = default) =>
        await GetAsync<List<HeroMatchupDto>>($"heroes/{heroId}/matchups", ct);

    public async Task<int> CountProMatchesAsync(string patch, CancellationToken ct = default)
    {
        var sql =
            "SELECT count(*) AS n FROM matches m " +
            "JOIN match_patch mp USING(match_id) JOIN leagues l USING(leagueid) " +
            $"WHERE mp.patch = {Quote(patch)} AND l.tier IN ({TierList()})";
        var res = await ExplorerAsync<CountRow>(sql, ct);
        return res.Count == 0 ? 0 : (int)res[0].N;
    }

    public async Task<IReadOnlyList<ProPlayerRow>> GetProPlayerRowsAsync(string patch, int maxMatches, CancellationToken ct = default)
    {
        var all = new List<ProPlayerRow>();
        long? before = null;
        var remaining = maxMatches;
        while (remaining > 0)
        {
            var page = Math.Min(remaining, _opt.ExplorerPageSize);
            var beforeClause = before is null
                ? ""
                : " AND m.match_id < " + before.Value.ToString(CultureInfo.InvariantCulture);
            var sql =
                "SELECT pm.match_id, pm.player_slot, pm.hero_id, pm.gold_per_min, pm.lane_role, sub.radiant_win, sub.duration " +
                "FROM player_matches pm JOIN (" +
                "SELECT m.match_id, m.radiant_win, m.duration FROM matches m " +
                "JOIN match_patch mp USING(match_id) JOIN leagues l USING(leagueid) " +
                $"WHERE mp.patch = {Quote(patch)} AND l.tier IN ({TierList()}){beforeClause} " +
                $"ORDER BY m.match_id DESC LIMIT {page}" +
                ") sub USING(match_id) ORDER BY pm.match_id DESC, pm.player_slot";
            var rows = await ExplorerAsync<ProPlayerRow>(sql, ct);
            if (rows.Count == 0) break;
            all.AddRange(rows);
            var matches = rows.Select(r => r.MatchId).Distinct().Count();
            before = rows.Min(r => r.MatchId);
            remaining -= matches;
            if (matches < page) break;
        }
        return all;
    }

    public async Task<IReadOnlyList<RealMatchRow>> GetRealMatchesAsync(string patch, int maxMatches, CancellationToken ct = default)
    {
        var all = new List<RealMatchRow>();
        long? before = null;
        while (all.Count < maxMatches)
        {
            var page = Math.Min(maxMatches - all.Count, _opt.ExplorerPageSize);
            var beforeClause = before is null
                ? ""
                : " AND m.match_id < " + before.Value.ToString(CultureInfo.InvariantCulture);
            var sql =
                "SELECT m.match_id, m.leagueid, l.tier, m.start_time, m.duration, m.radiant_win, " +
                "m.radiant_score, m.dire_score, m.radiant_team_id, m.dire_team_id, " +
                "m.radiant_gold_adv[11] AS gold10, m.radiant_gold_adv[21] AS gold20, " +
                "(SELECT min((o->>'time')::int) FROM unnest(m.objectives) o " +
                "WHERE o->>'type' = 'CHAT_MESSAGE_ROSHAN_KILL') AS first_roshan " +
                "FROM matches m JOIN match_patch mp USING(match_id) JOIN leagues l USING(leagueid) " +
                $"WHERE mp.patch = {Quote(patch)} AND l.tier IN ({TierList()}){beforeClause} " +
                $"ORDER BY m.match_id DESC LIMIT {page}";
            var rows = await ExplorerAsync<RealMatchRow>(sql, ct);
            if (rows.Count == 0) break;
            all.AddRange(rows);
            before = rows[^1].MatchId;
            if (rows.Count < page) break;
        }
        return all;
    }

    public async Task<IReadOnlyList<PickBanRow>> GetPicksBansAsync(IReadOnlyList<long> matchIds, CancellationToken ct = default)
    {
        const int chunk = 250; // mantém a URL curta
        var all = new List<PickBanRow>();
        for (var i = 0; i < matchIds.Count; i += chunk)
        {
            var ids = string.Join(",", matchIds.Skip(i).Take(chunk).Select(id => id.ToString(CultureInfo.InvariantCulture)));
            var sql = $"SELECT match_id, ord, is_pick, team, hero_id FROM picks_bans WHERE match_id IN ({ids}) ORDER BY match_id, ord";
            all.AddRange(await ExplorerAsync<PickBanRow>(sql, ct));
        }
        return all;
    }

    public async Task<MatchDetailDto> GetMatchAsync(long matchId, CancellationToken ct = default) =>
        await GetAsync<MatchDetailDto>($"matches/{matchId.ToString(CultureInfo.InvariantCulture)}", ct);

    public async Task<IReadOnlyList<string>> GetProPlayerNamesAsync(CancellationToken ct = default)
    {
        var rows = await GetAsync<List<ProPlayerDto>>("proPlayers", ct);
        return rows.SelectMany(r => new[] { r.Name, r.PersonaName })
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().ToList();
    }

    private sealed record ProPlayerDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("name")] public string? Name { get; init; }
        [System.Text.Json.Serialization.JsonPropertyName("personaname")] public string? PersonaName { get; init; }
    }

    private async Task<List<T>> ExplorerAsync<T>(string sql, CancellationToken ct)
    {
        var res = await GetAsync<ExplorerResponse<T>>("explorer?sql=" + Uri.EscapeDataString(sql), ct);
        if (res.Err is { ValueKind: not JsonValueKind.Null } err)
            throw new InvalidOperationException($"OpenDota explorer falhou: {err}");
        return res.Rows;
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var wait = _lastRequest + _nextInterval - time.GetUtcNow();
            if (wait > TimeSpan.Zero) await Task.Delay(wait, time, ct);
            RequestCount++;
            using var response = await http.GetAsync(WithKey(path), ct);
            _lastRequest = time.GetUtcNow();
            _nextInterval = IntervalAfter(response);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<T>(Json, ct);
            return result ?? throw new InvalidOperationException($"Resposta vazia de {path}");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// O limite do plano gratuito é por minuto e o OpenDota informa o saldo em X-Rate-Limit-Remaining-Minute.
    /// Com saldo baixo, espera a janela do minuto esvaziar em vez de tomar 429.
    /// </summary>
    internal TimeSpan IntervalAfter(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-Rate-Limit-Remaining-Minute", out var values)
            && int.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var remaining)
            && remaining <= _opt.MinuteReserve)
            return TimeSpan.FromSeconds(61);
        return _opt.MinInterval;
    }

    private string WithKey(string path)
    {
        if (string.IsNullOrWhiteSpace(_opt.ApiKey)) return path;
        var sep = path.Contains('?') ? '&' : '?';
        return $"{path}{sep}api_key={Uri.EscapeDataString(_opt.ApiKey)}";
    }

    private string TierList() => string.Join(",", _opt.LeagueTiers.Select(Quote));

    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";
}
