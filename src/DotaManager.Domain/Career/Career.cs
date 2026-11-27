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
    public string MetaPatch { get; set; } = "";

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
    public List<(int Season, string Tournament, int TeamId)> Champions { get; set; } = [];
    /// <summary>Histórico de forma: desempenho dos últimos jogos de cada jogador.</summary>
    public Dictionary<int, List<double>> RecentPerformance { get; set; } = [];
    /// <summary>Semanas que o scout do time humano observou cada jogador (seção 5.5).</summary>
    public Dictionary<int, int> ScoutWeeks { get; set; } = [];
    public int NextPlayerId { get; set; } = 1;
    public int NextTeamId { get; set; } = 1;
    public int NextFixtureId { get; set; } = 1;

    public Team HumanTeam => Teams[HumanTeamId];

    public Team? TeamOf(int playerId) =>
        Contracts.TryGetValue(playerId, out var c) && Teams.TryGetValue(c.TeamId, out var t) ? t : null;

    public IEnumerable<Player> FreeAgents => Players.Values.Where(p => !Contracts.ContainsKey(p.Id));

    public IEnumerable<Team> TeamsIn(string region) => Teams.Values.Where(t => t.Region == region);

    public void Message(InboxKind kind, string title, string body) =>
        Inbox.Add(new InboxMessage(Season, Week, kind, title, body));
}
