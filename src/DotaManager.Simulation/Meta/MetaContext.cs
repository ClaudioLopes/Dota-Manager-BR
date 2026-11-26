using DotaManager.Domain.Calibration;
using DotaManager.Domain.Meta;

namespace DotaManager.Simulation.Meta;

[Flags]
public enum HeroRoles
{
    None = 0, Carry = 1, Support = 2, Nuker = 4, Disabler = 8, Initiator = 16,
    Durable = 32, Escape = 64, Pusher = 128, Jungler = 256,
}

/// <summary>
/// O MetaSnapshot em arrays, para o draft caber em 200 ms por passo (seção 6.4): counter e sinergia
/// ficam em matrizes indexadas pelo índice interno do herói.
/// </summary>
public sealed class MetaContext
{
    private readonly Dictionary<int, int> _index;

    public string Patch { get; }
    public int Count { get; }
    public int[] HeroIds { get; }
    public string[] Names { get; }
    public double[] Power { get; }
    public HeroTier[] Tiers { get; }
    public HeroRoles[] Roles { get; }
    public bool[] DealsMagic { get; }
    public bool[] DealsPhysical { get; }
    /// <summary>[herói, fase] com fase 0 = early, 1 = mid, 2 = late.</summary>
    public double[,] Curve { get; }
    /// <summary>[herói, posição−1].</summary>
    public double[,] Positions { get; }
    /// <summary>[a, b] = Counter(a contra b), em log-odds.</summary>
    public double[,] Counter { get; }
    /// <summary>[a, b] = Sinergia(a com b), simétrica.</summary>
    public double[,] Synergy { get; }
    /// <summary>Frequência real de pick e ban por fase [herói, fase]; zeros se não houver priors.</summary>
    public double[,] PickPrior { get; }
    public double[,] BanPrior { get; }
    public bool HasPriors { get; }

    public MetaContext(MetaSnapshot snapshot, DraftPriors? priors = null)
    {
        var heroes = snapshot.Heroes.OrderBy(h => h.HeroId).ToList();
        Patch = snapshot.Patch;
        Count = heroes.Count;
        HeroIds = heroes.Select(h => h.HeroId).ToArray();
        _index = HeroIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        Names = heroes.Select(h => h.Name).ToArray();
        Power = heroes.Select(h => h.HeroPower).ToArray();
        Tiers = heroes.Select(h => h.Tier).ToArray();
        Roles = heroes.Select(h => ParseRoles(h.Roles)).ToArray();
        DealsMagic = heroes.Select(h => h.Roles.Contains("Nuker") || h.PrimaryAttr == "int").ToArray();
        DealsPhysical = heroes.Select(h => h.Roles.Contains("Carry") || h.PrimaryAttr == "agi").ToArray();

        Curve = new double[Count, 3];
        Positions = new double[Count, 5];
        for (var i = 0; i < Count; i++)
        {
            Curve[i, 0] = heroes[i].CurveEarly;
            Curve[i, 1] = heroes[i].CurveMid;
            Curve[i, 2] = heroes[i].CurveLate;
            for (var p = 0; p < 5; p++) Positions[i, p] = heroes[i].PositionDistribution[p];
        }

        Counter = new double[Count, Count];
        Synergy = new double[Count, Count];
        foreach (var pair in snapshot.Pairs)
        {
            if (!_index.TryGetValue(pair.HeroA, out var a) || !_index.TryGetValue(pair.HeroB, out var b)) continue;
            Counter[a, b] = pair.Counter;
            if (pair.Synergy != 0)
            {
                Synergy[a, b] = pair.Synergy;
                Synergy[b, a] = pair.Synergy;
            }
        }

        PickPrior = new double[Count, 3];
        BanPrior = new double[Count, 3];
        if (priors is not null)
        {
            HasPriors = true;
            foreach (var h in priors.Heroes)
            {
                if (!_index.TryGetValue(h.HeroId, out var i)) continue;
                for (var f = 0; f < 3; f++)
                {
                    PickPrior[i, f] = h.PickRate[f];
                    BanPrior[i, f] = h.BanRate[f];
                }
            }
        }
    }

    public int IndexOf(int heroId) => _index.TryGetValue(heroId, out var i) ? i : -1;

    public bool Has(int heroIndex, HeroRoles role) => (Roles[heroIndex] & role) != 0;

    public bool IsViable(int heroIndex, int position) =>
        Positions[heroIndex, position - 1] >= HeroMeta.ViablePositionThreshold;

    /// <summary>
    /// Encaixe do herói na posição, de 0 a 1: presença nela dividida pela presença na posição principal.
    /// Pudge pos 4 = 0,79 do encaixe da pos 3 (a principal dele); Spectre pos 3 ≈ 0.
    /// </summary>
    public double PositionFit(int heroIndex, int position)
    {
        double max = 0;
        for (var p = 0; p < 5; p++) max = Math.Max(max, Positions[heroIndex, p]);
        return max <= 0 ? 0 : Positions[heroIndex, position - 1] / max;
    }

    public int ViablePositionCount(int heroIndex)
    {
        var n = 0;
        for (var p = 1; p <= 5; p++) if (IsViable(heroIndex, p)) n++;
        return n;
    }

    public static HeroRoles ParseRoles(IEnumerable<string> roles)
    {
        var r = HeroRoles.None;
        foreach (var s in roles)
            if (Enum.TryParse<HeroRoles>(s, ignoreCase: true, out var flag)) r |= flag;
        return r;
    }
}
