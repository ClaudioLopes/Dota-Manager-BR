using DotaManager.Domain.Players;

namespace DotaManager.Domain.Career;

/// <summary>Uma região (seção 8.6). TalentModifier desloca a força dos jogadores gerados nela.</summary>
public sealed record Region(string Code, string Name, double TalentModifier);

/// <summary>Estado completo de uma carreira: o mundo inteiro, não só o time do jogador.</summary>
public sealed class Career
{
    public int Seed { get; set; }
    public Difficulty Difficulty { get; set; } = Difficulty.Normal;
    public int Season { get; set; } = 1;
    /// <summary>Semana atual, 1 a 28 (seção 2). Ainda não resolvida.</summary>
    public int Week { get; set; } = 1;
    public int HumanTeamId { get; set; }
    /// <summary>Confiança da diretoria, 0 a 100. Em 0 o manager é demitido.</summary>
    public double BoardConfidence { get; set; } = 60;
    public SeasonGoal Goal { get; set; }
    public bool Fired { get; set; }
    /// <summary>Times que querem contratar o manager demitido (JobMarket).</summary>
    public List<int> JobOffers { get; set; } = [];
    public string MetaPatch { get; set; } = "";
    /// <summary>
    /// Snapshot do meta que esta carreira usa. Patch novo só entra na virada de temporada (seção 3.5): a carreira
    /// nunca muda de meta no meio de uma temporada, mesmo que o job de sync traga dados novos.
    /// </summary>
    public int MetaSnapshotId { get; set; }

    public List<Region> Regions { get; set; } = [];
    public Dictionary<int, Team> Teams { get; set; } = [];
    public Dictionary<int, Player> Players { get; set; } = [];
    /// <summary>Por jogador. Quem não tem contrato é agente livre.</summary>
    public Dictionary<int, Contract> Contracts { get; set; } = [];
    public List<Fixture> Fixtures { get; set; } = [];
    public List<InboxMessage> Inbox { get; set; } = [];
    public List<FinanceEntry> Finance { get; set; } = [];
    public List<Transfer> Transfers { get; set; } = [];
    /// <summary>Pontos de circuito da temporada atual por time.</summary>
    public Dictionary<int, double> CircuitPoints { get; set; } = [];
    /// <summary>Semanas fora por burnout (seção 5.3), por jogador.</summary>
    public Dictionary<int, int> Unavailable { get; set; } = [];
    /// <summary>Times classificados para o TI da temporada atual.</summary>
    public List<int> TiTeams { get; set; } = [];
    /// <summary>Colocação final no TI da temporada atual (1 = campeão).</summary>
    public Dictionary<int, int> TiPlacement { get; set; } = [];
    /// <summary>Campeões por temporada: regional (por região) e do TI.</summary>
    public List<ChampionEntry> Champions { get; set; } = [];
    /// <summary>Semana em resolução, pausada no draft ao vivo (null quando nenhuma semana está aberta).</summary>
    public WeekState? PendingWeek { get; set; }
    /// <summary>Jogo do time humano esperando as escolhas do draft ao vivo.</summary>
    public LiveGame? LiveGame { get; set; }
    /// <summary>Relatórios das partidas do time humano (últimas 2 temporadas).</summary>
    public List<MatchReport> MatchReports { get; set; } = [];
    /// <summary>Derrotas seguidas com o manager conduzindo o draft (seção 6.2: com 3 o capitão pede autonomia).</summary>
    public int LiveDraftLossStreak { get; set; }
    /// <summary>Propostas da IA pelos jogadores do time humano.</summary>
    public List<ReceivedOffer> ReceivedOffers { get; set; } = [];
    public int NextOfferId { get; set; } = 1;
    /// <summary>Coaches disponíveis para contratação (renovado a cada temporada).</summary>
    public List<Coach> CoachMarket { get; set; } = [];
    public int CoachMarketSeason { get; set; }
    /// <summary>Propostas de patrocínio da temporada para o time humano; a escolhida vira <see cref="Sponsor"/>.</summary>
    public List<SponsorDeal> SponsorOffers { get; set; } = [];
    public SponsorDeal? Sponsor { get; set; }
    /// <summary>Jogadores que o scout do time humano está observando (máximo 5).</summary>
    public HashSet<int> ScoutWatch { get; set; } = [];
    /// <summary>Jogadores do time humano postos à venda: nas semanas de janela, times interessados fazem propostas.</summary>
    public HashSet<int> ForSale { get; set; } = [];
    /// <summary>Acompanhar os jogos do time humano ao vivo (a semana pausa em cada um). Desligado, a semana corre direto.</summary>
    public bool WatchLive { get; set; } = true;
    /// <summary>Histórico de forma: desempenho dos últimos jogos de cada jogador.</summary>
    public Dictionary<int, List<double>> RecentPerformance { get; set; } = [];
    /// <summary>Semanas que o scout do time humano observou cada jogador (seção 5.5).</summary>
    public Dictionary<int, int> ScoutWeeks { get; set; } = [];
    public int NextPlayerId { get; set; } = 1;
    public int NextTeamId { get; set; } = 1;
    public int NextFixtureId { get; set; } = 1;

    [System.Text.Json.Serialization.JsonIgnore]
    public Team HumanTeam => Teams[HumanTeamId];

    public Team? TeamOf(int playerId) =>
        Contracts.TryGetValue(playerId, out var c) && Teams.TryGetValue(c.TeamId, out var t) ? t : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<Player> FreeAgents => Players.Values.Where(p => !Contracts.ContainsKey(p.Id));

    /// <summary>Times da primeira divisão da região (a liga regional).</summary>
    public IEnumerable<Team> TeamsIn(string region) => TeamsIn(region, 1);

    public IEnumerable<Team> TeamsIn(string region, int division) => Teams.Values.Where(t => t.Region == region && t.Division == division);

    public void Message(InboxKind kind, string title, string body) =>
        Inbox.Add(new InboxMessage(Season, Week, kind, title, body));
}
