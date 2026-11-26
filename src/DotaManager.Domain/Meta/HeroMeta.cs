namespace DotaManager.Domain.Meta;

public enum HeroTier { S, A, B, C, D }

public sealed class HeroMeta
{
    public int MetaSnapshotId { get; set; }
    public int HeroId { get; set; }
    public required string Name { get; set; }
    public string ImgUrl { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public List<string> Roles { get; set; } = [];
    public string PrimaryAttr { get; set; } = "";
    public string AttackType { get; set; } = "";

    public int ProPick { get; set; }
    public int ProWin { get; set; }
    public int ProBan { get; set; }

    /// <summary>Winrate pro encolhido em direção a 50% (seção 3.1).</summary>
    public double WrPro { get; set; }
    public double Presence { get; set; }
    public double WrHigh { get; set; }
    public double MetaScore { get; set; }
    /// <summary>clamp(50 + 12 × MetaScore, 20, 90).</summary>
    public double HeroPower { get; set; }
    public HeroTier Tier { get; set; }

    /// <summary>Multiplicadores de potência por fase (seção 7.2).</summary>
    public double CurveEarly { get; set; } = 1.0;
    public double CurveMid { get; set; } = 1.0;
    public double CurveLate { get; set; } = 1.0;
    public bool CurveFromData { get; set; }

    /// <summary>Fração de jogos em cada posição; índice 0 = pos 1 ... índice 4 = pos 5 (seção 3.4).</summary>
    public double[] PositionDistribution { get; set; } = new double[5];

    public const double ViablePositionThreshold = 0.15;

    public bool IsViableAt(int position) =>
        position is >= 1 and <= 5 && PositionDistribution[position - 1] >= ViablePositionThreshold;

    public IEnumerable<int> ViablePositions() =>
        Enumerable.Range(1, 5).Where(IsViableAt);
}
