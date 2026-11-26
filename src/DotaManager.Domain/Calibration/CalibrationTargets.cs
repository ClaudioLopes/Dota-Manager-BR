namespace DotaManager.Domain.Calibration;

/// <summary>Estatística com média, dispersão e tolerância para o SimRunner (DESIGN.md 11.2).</summary>
public sealed record DistributionTarget
{
    public double Mean { get; init; }
    public double StdDev { get; init; }
    public double P10 { get; init; }
    public double P90 { get; init; }
    public int Sample { get; init; }
    /// <summary>Tolerância absoluta aceita na média (mesma unidade da métrica).</summary>
    public double Tolerance { get; init; }
}

/// <summary>Uma taxa (0 a 1) medida em partidas reais.</summary>
public sealed record RateTarget
{
    public double Value { get; init; }
    public int Sample { get; init; }
    public double Tolerance { get; init; }
}

/// <summary>Metas do motor medidas em campeonatos reais; substituem os chutes da seção 7.8.</summary>
public sealed record CalibrationTargets
{
    public DateTimeOffset GeneratedAt { get; init; }
    public IReadOnlyList<string> Patches { get; init; } = [];
    public int MatchCount { get; init; }

    /// <summary>Duração em minutos. Calibra intervalo entre eventos e regra de high ground.</summary>
    public required DistributionTarget DurationMin { get; init; }
    /// <summary>Kills somadas dos dois times. Calibra kills por luta.</summary>
    public required DistributionTarget KillsPerMatch { get; init; }
    /// <summary>Vantagem de ouro do Radiant aos 10 min. Calibra o ganho máximo por lane.</summary>
    public required DistributionTarget Gold10 { get; init; }
    /// <summary>Média de |vantagem de ouro| aos 10 min.</summary>
    public required DistributionTarget AbsGold10 { get; init; }
    /// <summary>P(vitória | 10k+ atrás aos 20 min). Calibra o teto da vantagem de NW.</summary>
    public required RateTarget ComebackRate10kAt20 { get; init; }
    /// <summary>P(vitória | 5k+ atrás aos 20 min). Com 10k a virada quase não acontece, então esta dá mais sinal.</summary>
    public required RateTarget ComebackRate5kAt20 { get; init; }
    /// <summary>Winrate do time que fez o primeiro pick.</summary>
    public required RateTarget FirstPickWinrate { get; init; }
    /// <summary>Minuto do primeiro Roshan.</summary>
    public required DistributionTarget FirstRoshanMin { get; init; }
    /// <summary>Fração de partidas que terminam antes de 25 min.</summary>
    public required RateTarget Under25MinRate { get; init; }
    /// <summary>Winrate do Radiant (vantagem de lado; cosmético no MVP, mas útil para conferência).</summary>
    public required RateTarget RadiantWinrate { get; init; }
}
