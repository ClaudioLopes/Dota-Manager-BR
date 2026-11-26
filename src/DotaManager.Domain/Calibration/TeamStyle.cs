namespace DotaManager.Domain.Calibration;

/// <summary>Métricas brutas de estilo medidas num time real (o time de origem não é gravado).</summary>
public sealed record TeamStyleMetrics
{
    public double AvgDurationMin { get; init; }
    public double KillsPerMin { get; init; }
    /// <summary>Heróis distintos escolhidos nas últimas N partidas do time.</summary>
    public int HeroPoolSize { get; init; }
    /// <summary>Fração dos picks com role Pusher.</summary>
    public double PushHeroRate { get; init; }
    /// <summary>Fração dos picks com curva de late game ≥ 1,05.</summary>
    public double LateHeroRate { get; init; }
}

/// <summary>Multiplicadores de peso na escolha do próximo evento (seção 7.5). 1,0 = neutro.</summary>
public sealed record EventWeights
{
    public double Teamfight { get; init; } = 1;
    public double Push { get; init; } = 1;
    public double PickOff { get; init; } = 1;
    public double Farm { get; init; } = 1;
    public double Roshan { get; init; } = 1;
}

/// <summary>Molde de estilo para times da IA (DESIGN.md 11.4). Sem nome nem ID do time real.</summary>
public sealed record TeamStyleProfile
{
    public required string Id { get; init; }
    /// <summary>"luta", "push", "late game" ou "equilibrado".</summary>
    public required string Label { get; init; }
    public required TeamStyleMetrics Metrics { get; init; }
    public required EventWeights EventWeights { get; init; }
    /// <summary>Preferências de draft, em z-score em relação aos outros perfis.</summary>
    public double DraftPushBias { get; init; }
    public double DraftLateBias { get; init; }
    public double DraftPoolBreadth { get; init; }
}

public sealed record TeamStyles
{
    public DateTimeOffset GeneratedAt { get; init; }
    public IReadOnlyList<string> Patches { get; init; } = [];
    public int MinMatchesPerTeam { get; init; }
    public IReadOnlyList<TeamStyleProfile> Profiles { get; init; } = [];
}
