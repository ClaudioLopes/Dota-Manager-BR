namespace DotaManager.Domain.Calibration;

/// <summary>Frequências de draft de um herói em partidas reais (DESIGN.md 11.3). Índice 0 = fase 1.</summary>
public sealed record HeroDraftPrior
{
    public int HeroId { get; init; }
    public string Name { get; init; } = "";
    /// <summary>Fração das partidas em que o herói foi banido em cada fase (3 valores).</summary>
    public double[] BanRate { get; init; } = new double[3];
    /// <summary>Fração das partidas em que o herói foi escolhido em cada fase (3 valores).</summary>
    public double[] PickRate { get; init; } = new double[3];
    /// <summary>Fração das partidas em que o herói foi o primeiro pick do draft.</summary>
    public double FirstPickRate { get; init; }

    public double TotalBanRate => BanRate.Sum();
    public double TotalPickRate => PickRate.Sum();
}

public sealed record DraftPriors
{
    public required string Patch { get; init; }
    public DateTimeOffset GeneratedAt { get; init; }
    public int MatchCount { get; init; }
    /// <summary>Peso do patch atual se misturado com o anterior (seção 3.5).</summary>
    public double BlendWeight { get; init; } = 1.0;
    /// <summary>Fração dos drafts reais com exatamente a sequência de data/draft-order.json.</summary>
    public double DraftOrderAgreement { get; init; }
    public IReadOnlyList<HeroDraftPrior> Heroes { get; init; } = [];
}
