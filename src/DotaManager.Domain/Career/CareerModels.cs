using DotaManager.Domain.Calibration;
using DotaManager.Domain.Draft;

namespace DotaManager.Domain.Career;

public enum Difficulty { Facil, Normal, Dificil }

public enum TournamentType { Liga, Playoff, Qualificatorio, TheInternational }

/// <summary>Meta da temporada definida pela diretoria conforme o prestígio (seção 2).</summary>
public enum SeasonGoal { NaoSerRebaixado, Top4Liga, ClassificarTi, Top8Ti, VencerTi }

public enum ContractRole { Titular, Reserva }

/// <summary>Tipos de treino (seção 5.1). Scrim fica para a fase 2 do produto.</summary>
public enum TrainingType { LastHitMecanica, Laning, ReplayReview, TeamfightDrills, PoolDeHeroi, EstrategiaDraft, Descanso, Scouting }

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

/// <summary>Resumo de um jogo da série (o log completo fica no MatchResult quando há narração).</summary>
public sealed record GameSummary(int Winner, double DurationMin, int KillsA, int KillsB, string KeyFactor, int Seed);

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
    public bool Played => Games.Count > 0;
    public int Winner => !Played ? -1 : WinsA > WinsB ? TeamA : TeamB;
    public int Loser => !Played ? -1 : WinsA > WinsB ? TeamB : TeamA;
}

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
