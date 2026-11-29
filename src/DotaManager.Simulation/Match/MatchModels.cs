using DotaManager.Domain.Career;
using DotaManager.Domain.Calibration;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Draft;

namespace DotaManager.Simulation.Match;

/// <summary>Um time em partida. Lineup[i] joga a posição i+1 com o herói Heroes[i] (índice do MetaContext).</summary>
public sealed record MatchTeam
{
    public required string Name { get; init; }
    public string Tag { get; init; } = "";
    public required IReadOnlyList<Player> Lineup { get; init; }
    public int CaptainSlot { get; init; } = 4;
    /// <summary>0 a 100 (seção 5.4).</summary>
    public double Teamplay { get; init; } = 60;
    public double MetaFamiliarity { get; init; } = 70;
    /// <summary>Pesos de evento do perfil de estilo (seção 11.4). Neutro por padrão.</summary>
    public EventWeights Style { get; init; } = new();

    public Player Captain => Lineup[CaptainSlot];
}

public sealed record MatchSetup
{
    /// <summary>Lado 0 = Radiant, lado 1 = Dire.</summary>
    public required MatchTeam Radiant { get; init; }
    public required MatchTeam Dire { get; init; }
    public required DraftResult Draft { get; init; }
    public int Seed { get; init; }
    /// <summary>Jogo decisivo (jogo 3 de BO3, jogos 4 e 5 de BO5): Compostura entra (seção 7.3).</summary>
    public bool Decisive { get; init; }
    /// <summary>Sem narração a simulação é mais rápida; o resultado é o mesmo.</summary>
    public bool Narrate { get; init; } = true;
    /// <summary>Chamadas táticas (partida ao vivo). Cada uma vale para eventos depois do minuto dela.</summary>
    public IReadOnlyList<StanceOrder> Orders { get; init; } = [];
}

/// <summary>Postura tática de um lado a partir de um minuto (estritamente depois dele).</summary>
public sealed record StanceOrder(int Side, double FromMinute, MatchStance Stance);

public enum MatchEventKind
{
    FirstBlood, LaneKill, LaneResult, Gank, GankFail, Rune, Tower, Teamfight, PickOff, PickOffFail,
    Smoke, SmokeFail, Push, PushFail, Roshan, SafeFarm, Barracks, SiegeFail, Buyback, Throw, Ancient,
}

public sealed record MatchEvent(double Minute, MatchEventKind Kind, int Side, string Text)
{
    /// <summary>Abates de cada lado e vantagem de ouro do Radiant no momento do evento (para assistir a partida ao vivo).</summary>
    public int[] Score { get; init; } = [0, 0];
    public double NetWorthDiff { get; init; }

    public string Clock => $"[{(int)Minute:00}:{(int)((Minute - Math.Floor(Minute)) * 60):00}]";
    public override string ToString() => $"{Clock} {Text}";
}

/// <summary>Fatores que movem a chance de vitória (seção 7.7).</summary>
public enum MatchFactor { Draft, Lanes, Nivel, Fadiga, Compostura, Sorte }

/// <summary>Impacto de cada fator na chance de vitória do Radiant, em pontos percentuais.</summary>
public sealed record FactorReport(IReadOnlyDictionary<MatchFactor, double> RadiantImpact)
{
    public double For(int side, MatchFactor f) => side == 0 ? RadiantImpact[f] : -RadiantImpact[f];
}

public sealed record KeyFactor(MatchFactor Factor, double ImpactPct, string Sentence);

public sealed record PlayerLine(int Side, int Slot, string Nick, int HeroIndex, int Kills, int Deaths, double NetWorth);

public sealed record MatchResult
{
    public int Winner { get; init; }
    public double DurationMin { get; init; }
    public int[] Kills { get; init; } = new int[2];
    /// <summary>Vantagem de ouro do Radiant aos 10 e aos 20 min (null se a partida acabou antes).</summary>
    public double Gold10 { get; init; }
    public double? Gold20 { get; init; }
    public double? FirstRoshanMin { get; init; }
    public double FinalNetWorthDiff { get; init; }
    public required IReadOnlyList<MatchEvent> Events { get; init; }
    public required IReadOnlyList<PlayerLine> Players { get; init; }
    public required FactorReport Factors { get; init; }
    /// <summary>Fator decisivo visto pelo perdedor.</summary>
    public required KeyFactor KeyFactor { get; init; }
    public required DraftResult Draft { get; init; }
    public int Seed { get; init; }
    public int TotalKills => Kills[0] + Kills[1];
}
