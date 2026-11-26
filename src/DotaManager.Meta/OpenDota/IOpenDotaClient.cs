namespace DotaManager.Meta.OpenDota;

public interface IOpenDotaClient
{
    Task<IReadOnlyList<PatchDto>> GetPatchesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<HeroStatDto>> GetHeroStatsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<HeroMatchupDto>> GetMatchupsAsync(int heroId, CancellationToken ct = default);
    Task<int> CountProMatchesAsync(string patch, CancellationToken ct = default);
    /// <summary>Linhas jogador-partida das <paramref name="maxMatches"/> partidas pro mais recentes do patch.</summary>
    Task<IReadOnlyList<ProPlayerRow>> GetProPlayerRowsAsync(string patch, int maxMatches, CancellationToken ct = default);
    /// <summary>Resumo das <paramref name="maxMatches"/> partidas premium/professional mais recentes do patch.</summary>
    Task<IReadOnlyList<RealMatchRow>> GetRealMatchesAsync(string patch, int maxMatches, CancellationToken ct = default);
    /// <summary>Picks e bans das partidas dadas, ordenados por partida e ord.</summary>
    Task<IReadOnlyList<PickBanRow>> GetPicksBansAsync(IReadOnlyList<long> matchIds, CancellationToken ct = default);
    Task<MatchDetailDto> GetMatchAsync(long matchId, CancellationToken ct = default);
    /// <summary>Nicks de jogadores profissionais (GET /proPlayers), só para rejeitar coincidências na geração.</summary>
    Task<IReadOnlyList<string>> GetProPlayerNamesAsync(CancellationToken ct = default);
}

public sealed class OpenDotaOptions
{
    public const string Section = "OpenDota";
    public string BaseUrl { get; set; } = "https://api.opendota.com/api/";
    /// <summary>Opcional: dá limites maiores (seção 3).</summary>
    public string? ApiKey { get; set; }
    /// <summary>Intervalo mínimo entre requisições. 1,2 s deixa folga no limite de 60 por minuto.</summary>
    public TimeSpan MinInterval { get; set; } = TimeSpan.FromSeconds(1.2);
    /// <summary>Quando o saldo do minuto chega a este valor, o cliente espera a janela virar.</summary>
    public int MinuteReserve { get; set; } = 3;
    /// <summary>Só ligas premium/professional entram nas consultas do explorer.</summary>
    public string[] LeagueTiers { get; set; } = ["premium", "professional"];
    public int ExplorerPageSize { get; set; } = 500;
}
