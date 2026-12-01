using DotaManager.Domain.Calibration;
using DotaManager.Domain.Draft;

namespace DotaManager.Domain.Career;

public enum Difficulty { Facil, Normal, Dificil }

/// <summary>Novos valores sempre no fim: o JSON salvo usa o nome, mas a ordem mantém comparações estáveis.</summary>
public enum TournamentType { Liga, Playoff, Qualificatorio, TheInternational, SegundaDivisao }

/// <summary>Meta da temporada definida pela diretoria conforme o prestígio (seção 2).</summary>
/// <summary>SubirDeDivisao é a meta de quem está na segunda divisão e fica fora da escala das outras (Board.Met).</summary>
public enum SeasonGoal { NaoSerRebaixado, Top4Liga, ClassificarTi, Top8Ti, VencerTi, SubirDeDivisao }

public enum ContractRole { Titular, Reserva }

/// <summary>Tipos de treino (seção 5.1). Scrim: treino misto contra outro time (sempre no fim do enum: o JSON salvo usa o nome).</summary>
public enum TrainingType { LastHitMecanica, Laning, ReplayReview, TeamfightDrills, PoolDeHeroi, EstrategiaDraft, Descanso, Scouting, Scrim }

/// <summary>Plano de treino de IA por perfil (seção 8.6).</summary>
public enum AiTrainingProfile { Equilibrado, Agressivo, FocoDraft }

public enum InboxKind { Patch, Contrato, Moral, Transferencia, Patrocinio, Resultado, Diretoria, Lesao, Geral }

/// <summary>Coach (seção 8.4): três atributos de 1 a 20.</summary>
public sealed class Coach
{
    public required string Name { get; set; }
    public double Quality { get; set; } = 10;
    public double Draft { get; set; } = 10;
    public double PeopleManagement { get; set; } = 10;
    public double WeeklySalary { get; set; } = 3000;
}

/// <summary>Contrato (seção 8.2). Vale até o fim da temporada <see cref="EndSeason"/>.</summary>
public sealed class Contract
{
    public int PlayerId { get; set; }
    public int TeamId { get; set; }
    public double WeeklySalary { get; set; }
    public int EndSeason { get; set; }
    public double ReleaseClause { get; set; }
    public ContractRole PromisedRole { get; set; }
    public double TitleBonus { get; set; }
    /// <summary>Semanas seguidas em que a promessa de titular foi quebrada.</summary>
    public int WeeksRoleBroken { get; set; }
    /// <summary>Como o contrato nasceu: inicial, compra, agente livre, renovação ou stand-in.</summary>
    public string Origin { get; set; } = "inicial";
}

/// <summary>Distribuição dos 10 slots semanais (seção 5).</summary>
public sealed class TrainingPlan
{
    public const int SlotsPerWeek = 10;
    public Dictionary<TrainingType, int> Slots { get; set; } = [];

    public int Total => Slots.Values.Sum();
    public int Of(TrainingType t) => Slots.GetValueOrDefault(t);

    public static TrainingPlan Of(params (TrainingType Type, int Slots)[] items) =>
        new() { Slots = items.ToDictionary(i => i.Type, i => i.Slots) };
}

public sealed class Team
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Tag { get; set; }
    public required string Region { get; set; }
    /// <summary>1 = liga regional; 2 = segunda divisão (só existe na região do time humano).</summary>
    public int Division { get; set; } = 1;
    public bool IsHuman { get; set; }
    public double Cash { get; set; }
    /// <summary>0 a 100 (seção 8.5).</summary>
    public double Prestige { get; set; }
    public double Teamplay { get; set; } = 50;
    public double MetaFamiliarity { get; set; } = 60;
    public AiTrainingProfile AiProfile { get; set; }
    /// <summary>Perfil de estilo vindo de team-styles.json (seção 11.4).</summary>
    public EventWeights Style { get; set; } = new();
    public string StyleLabel { get; set; } = "equilibrado";
    public Coach? Coach { get; set; }
    /// <summary>Elenco completo (5 a 7 jogadores).</summary>
    public List<int> Roster { get; set; } = [];
    /// <summary>Titulares por posição: Starters[0] é a pos 1. −1 = vazio.</summary>
    public int[] Starters { get; set; } = [-1, -1, -1, -1, -1];
    public int CaptainId { get; set; } = -1;
    public TrainingPlan Training { get; set; } = new();
    public DraftGuidelines Guidelines { get; set; } = new();
    /// <summary>Semanas seguidas com caixa negativo (seção 2: 4 semanas derrubam a diretoria).</summary>
    public int WeeksNegativeCash { get; set; }
    public double WeeklySponsor { get; set; }
    /// <summary>Campanha recente, usada no reshuffle da off-season (seção 12).</summary>
    public int LastSeasonTiPlacement { get; set; }
    public int Titles { get; set; }
    public int Aegis { get; set; }
}

/// <summary>Diretrizes do manager humano (ou da IA) para o draft (seção 6.2).</summary>
public sealed record DraftGuidelines
{
    public DraftInterference Level { get; init; } = DraftInterference.Livre;
    public IReadOnlyList<int> PriorityBans { get; init; } = [];
    public DraftStyle Style { get; init; } = DraftStyle.Nenhum;
}

/// <summary>
/// Resumo de um jogo da série (o log completo fica no MatchResult quando há narração). Picks e bans por time
/// (HeroId) alimentam o relatório de scouting do adversário (seção 2, item 4).
/// </summary>
public sealed record GameSummary(int Winner, double DurationMin, int KillsA, int KillsB, string KeyFactor, int Seed,
    int[]? PicksA = null, int[]? PicksB = null, int[]? BansA = null, int[]? BansB = null);

public enum OfferStatus { Pendente, Aceita, Recusada, Expirada }

/// <summary>Proposta de um time da IA por um jogador do time humano (seção 8.1).</summary>
public sealed class ReceivedOffer
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public int FromTeamId { get; set; }
    public double Fee { get; set; }
    public double Salary { get; set; }
    public int Season { get; set; }
    public int Week { get; set; }
    /// <summary>Vale até o fim desta semana (inclusive).</summary>
    public int ExpiresWeek { get; set; }
    public OfferStatus Status { get; set; }
}

/// <summary>Contrato de patrocínio de uma temporada com meta e bônus (seção 8.5).</summary>
public sealed class SponsorDeal
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public double Weekly { get; set; }
    /// <summary>Meta do contrato; null = patrocínio fixo, sem bônus.</summary>
    public SeasonGoal? Goal { get; set; }
    public double Bonus { get; set; }
    public int Season { get; set; }
    public bool Paid { get; set; }
}

/// <summary>Uma série (BO1/BO3/BO5) do calendário. Winner: TeamA ou TeamB; −1 enquanto não jogada.</summary>
public sealed class Fixture
{
    public int Id { get; set; }
    public int Season { get; set; }
    public int Week { get; set; }
    public TournamentType Tournament { get; set; }
    public string? Region { get; set; }
    public required string Stage { get; set; }
    public int TeamA { get; set; }
    public int TeamB { get; set; }
    public int BestOf { get; set; } = 3;
    public int WinsA { get; set; }
    public int WinsB { get; set; }
    public List<GameSummary> Games { get; set; } = [];
    /// <summary>Série decidida (alguém chegou às vitórias necessárias).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Played => Math.Max(WinsA, WinsB) >= BestOf / 2 + 1;
    [System.Text.Json.Serialization.JsonIgnore]
    public int Winner => !Played ? -1 : WinsA > WinsB ? TeamA : TeamB;
    [System.Text.Json.Serialization.JsonIgnore]
    public int Loser => !Played ? -1 : WinsA > WinsB ? TeamB : TeamA;
}

public sealed record ChampionEntry(int Season, string Tournament, int TeamId);

/// <summary>Uma ação do draft ao vivo já aplicada (para reconstruir o estado entre requisições).</summary>
public sealed record LiveDraftAction(int HeroIndex, int Slot, bool ByHuman);

/// <summary>
/// Jogo do time humano parado no draft ao vivo (seção 6.5). A semana fica pausada até o draft terminar.
/// </summary>
/// <summary>Postura tática pedida durante a partida ao vivo. Novos valores sempre no fim.</summary>
public enum MatchStance { Equilibrado, Lutar, Objetivos, Farmar }

public sealed record TacticalCall(double Minute, MatchStance Stance);

public sealed class LiveGame
{
    /// <summary>Draft terminado: a partida está em andamento, revelada até <see cref="Revealed"/> minutos.</summary>
    public bool DraftDone { get; set; }
    /// <summary>O manager conduziu o draft (interferência "Ao vivo"): custa moral do capitão no fim do jogo.</summary>
    public bool HumanDrafted { get; set; }
    public double Revealed { get; set; }
    public List<TacticalCall> Calls { get; set; } = [];
    public int FixtureId { get; set; }
    public int GameNumber { get; set; }
    public int RadiantTeamId { get; set; }
    public int DireTeamId { get; set; }
    /// <summary>Lado do draft (0 = Radiant) que faz o first pick.</summary>
    public int FirstPickSide { get; set; }
    public int HumanSide { get; set; }
    public int Seed { get; set; }
    public int[] RadiantLineup { get; set; } = new int[5];
    public int[] DireLineup { get; set; } = new int[5];
    public List<LiveDraftAction> Actions { get; set; } = [];
}

/// <summary>O que a semana em resolução já fez (salvo junto com a carreira enquanto a semana está pausada).</summary>
public sealed class WeekState
{
    public static long Key(int player, int hero) => player * 1_000_000L + hero;
    public HashSet<long> PlayedHeroes { get; set; } = [];
    public HashSet<long> TrainedHeroes { get; set; } = [];
    public HashSet<int> Played { get; set; } = [];
    public HashSet<int> Scouted { get; set; } = [];
    public Dictionary<int, List<int>> SeriesResults { get; set; } = [];
    public List<int> PlayedFixtures { get; set; } = [];
    public List<int> HumanReports { get; set; } = [];
    public int InboxBefore { get; set; }
}

/// <summary>Relatório pós-jogo de uma partida do time humano (seção 2, item 7).</summary>
public sealed record MatchReport
{
    public int Id { get; init; }
    public int FixtureId { get; init; }
    public int GameNumber { get; init; }
    public int Season { get; init; }
    public int Week { get; init; }
    public string Stage { get; init; } = "";
    public int RadiantTeamId { get; init; }
    public int DireTeamId { get; init; }
    public int WinnerTeamId { get; init; }
    public double DurationMin { get; init; }
    public int[] Kills { get; init; } = new int[2];
    public int[][] PicksHeroIds { get; init; } = [[], []];
    public int[][] BansHeroIds { get; init; } = [[], []];
    public string[][] PlayerNicks { get; init; } = [[], []];
    public int[][] PlayerKills { get; init; } = [[], []];
    public int[][] PlayerDeaths { get; init; } = [[], []];
    public double[] DraftScore { get; init; } = new double[2];
    public int FirstPickSide { get; init; }
    public string KeyFactor { get; init; } = "";
    public Dictionary<string, double> Factors { get; init; } = [];
    public List<ReportEvent> Events { get; init; } = [];
    /// <summary>Ordem do draft (bans e picks), para reprisar ao vivo. Vazia em relatórios antigos.</summary>
    public List<DraftLogEntry> DraftLog { get; init; } = [];
}

/// <summary>Evento narrado. KillsR/KillsD e NetWorth: placar e vantagem de ouro do Radiant naquele momento (0 em relatórios antigos).</summary>
public sealed record ReportEvent(double Minute, string Clock, string Kind, int Side, string Text, int KillsR = 0, int KillsD = 0, double NetWorth = 0);

/// <summary>Um passo do draft: lado, pick ou ban, herói (id do OpenDota) e posição (-1 no ban).</summary>
public sealed record DraftLogEntry(int Side, bool IsPick, int HeroId, int Slot);

public sealed record InboxMessage(int Season, int Week, InboxKind Kind, string Title, string Body)
{
    public bool Read { get; set; }
}

public sealed record FinanceEntry(int Season, int Week, int TeamId, string Category, double Amount);

/// <summary>Transferência registrada (para histórico e testes de economia).</summary>
public sealed record Transfer(int Season, int Week, int PlayerId, int FromTeam, int ToTeam, double Fee, double Salary);

/// <summary>Classificação da liga regional.</summary>
public sealed record StandingRow(int TeamId, int SeriesWins, int SeriesLosses, int GameWins, int GameLosses)
{
    public int GameDiff => GameWins - GameLosses;
}
