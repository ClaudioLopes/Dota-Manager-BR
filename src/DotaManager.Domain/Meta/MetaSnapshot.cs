namespace DotaManager.Domain.Meta;

/// <summary>Snapshot do meta calculado a partir do OpenDota (DESIGN.md seção 3).</summary>
public sealed class MetaSnapshot
{
    public int Id { get; set; }
    public required string Patch { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Origem: "opendota", "seed" ou "blend".</summary>
    public required string Source { get; set; }
    /// <summary>Partidas pro do patch usadas no cálculo (base do peso de mistura, seção 3.5).</summary>
    public int ProMatchCount { get; set; }
    /// <summary>Peso do patch atual na mistura com o snapshot anterior (0 a 1).</summary>
    public double BlendWeight { get; set; } = 1.0;
    public List<HeroMeta> Heroes { get; set; } = [];
    public List<HeroPair> Pairs { get; set; } = [];

    public HeroMeta? FindHero(int heroId) => Heroes.Find(h => h.HeroId == heroId);
}
