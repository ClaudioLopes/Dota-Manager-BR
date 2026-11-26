using DotaManager.Domain.Meta;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Meta.Calculation;

/// <summary>Dados brutos de uma sincronização, já baixados. O cálculo é puro sobre eles.</summary>
public sealed record MetaInputs(
    string Patch,
    IReadOnlyList<HeroStatDto> HeroStats,
    IReadOnlyDictionary<int, IReadOnlyList<HeroMatchupDto>> Matchups,
    IReadOnlyList<ProPlayerRow> ProRows,
    int ProMatchCount);

public static class MetaSnapshotBuilder
{
    public const double HeuristicStoreThreshold = 0.03;

    public static MetaSnapshot Build(MetaInputs input, DateTimeOffset now, string source = "opendota")
    {
        var heroes = HeroPowerCalculator.Compute(input.HeroStats);
        var wr = heroes.ToDictionary(h => h.HeroId, h => h.WrPro);

        var positions = ProMatchAnalyzer.PositionDistributions(input.ProRows);
        var curves = ProMatchAnalyzer.Curves(input.ProRows);
        foreach (var h in heroes)
        {
            h.PositionDistribution = positions.TryGetValue(h.HeroId, out var dist) ? dist : RoleFallbacks.Positions(h.Roles);
            if (curves.TryGetValue(h.HeroId, out var c))
            {
                (h.CurveEarly, h.CurveMid, h.CurveLate) = c;
                h.CurveFromData = true;
            }
            else
            {
                (h.CurveEarly, h.CurveMid, h.CurveLate) = RoleFallbacks.Curve(h.Roles);
                h.CurveFromData = false;
            }
        }

        var counters = PairCalculator.Counters(input.Matchups, wr);
        var synergies = input.ProRows.Count > 0
            ? PairCalculator.Synergies(input.ProRows, wr)
            : HeuristicSynergies(heroes);

        return new MetaSnapshot
        {
            Patch = input.Patch,
            CreatedAt = now,
            Source = source,
            ProMatchCount = input.ProMatchCount,
            BlendWeight = 1.0,
            Heroes = heroes.OrderBy(h => h.HeroId).ToList(),
            Pairs = PairCalculator.Merge(counters, synergies),
        };
    }

    /// <summary>Atualização leve semanal (seção 3.5, item 3): só refaz força e tier a partir de heroStats novos.</summary>
    public static MetaSnapshot RefreshHeroPower(MetaSnapshot current, IReadOnlyList<HeroStatDto> stats, DateTimeOffset now)
    {
        var fresh = HeroPowerCalculator.Compute(stats).ToDictionary(h => h.HeroId);
        var copy = SnapshotBlender.Clone(current);
        copy.CreatedAt = now;
        foreach (var h in copy.Heroes)
        {
            if (!fresh.TryGetValue(h.HeroId, out var f)) continue;
            h.ProPick = f.ProPick; h.ProWin = f.ProWin; h.ProBan = f.ProBan;
            h.WrPro = f.WrPro; h.Presence = f.Presence; h.WrHigh = f.WrHigh;
        }
        HeroPowerCalculator.ApplyScores(copy.Heroes);
        return copy;
    }

    private static Dictionary<(int, int), double> HeuristicSynergies(List<HeroMeta> heroes)
    {
        var result = new Dictionary<(int, int), double>();
        for (var i = 0; i < heroes.Count; i++)
        for (var j = i + 1; j < heroes.Count; j++)
        {
            var s = PairCalculator.HeuristicSynergy(heroes[i], heroes[j]);
            if (Math.Abs(s) >= HeuristicStoreThreshold)
                result[(Math.Min(heroes[i].HeroId, heroes[j].HeroId), Math.Max(heroes[i].HeroId, heroes[j].HeroId))] = s;
        }
        return result;
    }
}
