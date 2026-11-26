namespace DotaManager.Domain.Meta;

/// <summary>
/// Relação entre dois heróis em log-odds (seções 3.2 e 3.3).
/// Counter é direcional (A contra B); Synergy é simétrica (A e B no mesmo time).
/// </summary>
public sealed class HeroPair
{
    public int MetaSnapshotId { get; set; }
    public int HeroA { get; set; }
    public int HeroB { get; set; }
    public double Synergy { get; set; }
    public double Counter { get; set; }
}
