using DotaManager.Domain.Draft;
using DotaManager.Domain.Calibration;
using DotaManager.Domain.Meta;

namespace DotaManager.Meta.RealData;

/// <summary>DESIGN.md 11.3: frequência de ban e pick por fase e taxa de first pick de cada herói.</summary>
public static class DraftPriorsCalculator
{
    public static DraftPriors Compute(
        string patch,
        IReadOnlyList<RealDraft> drafts,
        IReadOnlyList<DraftStep> order,
        IReadOnlyList<HeroMeta> heroes,
        DateTimeOffset now)
    {
        var n = drafts.Count;
        var bans = new Dictionary<int, double[]>();
        var picks = new Dictionary<int, double[]>();
        var first = new Dictionary<int, int>();

        foreach (var d in drafts)
        {
            var firstPickDone = false;
            foreach (var s in d.Steps)
            {
                var phase = order[s.Ord].Phase - 1;
                var target = s.IsPick ? picks : bans;
                if (!target.TryGetValue(s.HeroId, out var arr)) target[s.HeroId] = arr = new double[3];
                arr[phase]++;
                if (s.IsPick && !firstPickDone)
                {
                    first[s.HeroId] = first.GetValueOrDefault(s.HeroId) + 1;
                    firstPickDone = true;
                }
            }
        }

        double[] Rates(Dictionary<int, double[]> src, int hero) =>
            src.TryGetValue(hero, out var a) && n > 0 ? a.Select(x => Math.Round(x / n, 4)).ToArray() : new double[3];

        return new DraftPriors
        {
            Patch = patch,
            GeneratedAt = now,
            MatchCount = n,
            DraftOrderAgreement = Math.Round(Agreement(drafts, order), 4),
            Heroes = heroes.OrderBy(h => h.HeroId).Select(h => new HeroDraftPrior
            {
                HeroId = h.HeroId,
                Name = h.Name,
                BanRate = Rates(bans, h.HeroId),
                PickRate = Rates(picks, h.HeroId),
                FirstPickRate = n == 0 ? 0 : Math.Round(first.GetValueOrDefault(h.HeroId) / (double)n, 4),
            }).ToList(),
        };
    }

    /// <summary>Fração dos drafts com exatamente a sequência esperada.</summary>
    public static double Agreement(IReadOnlyList<RealDraft> drafts, IReadOnlyList<DraftStep> order)
    {
        if (drafts.Count == 0) return 0;
        var expected = order.Select(s => s.Code).ToList();
        return drafts.Count(d => d.Codes.SequenceEqual(expected)) / (double)drafts.Count;
    }

    /// <summary>Sequências reais mais comuns, para conferir a ordem de draft (DESIGN.md 6.1).</summary>
    public static IReadOnlyList<(string Sequence, int Count)> MostCommonSequences(IReadOnlyList<RealDraft> drafts, int top = 3) =>
        drafts.GroupBy(d => string.Join(" ", d.Codes))
            .Select(g => (g.Key, g.Count()))
            .OrderByDescending(x => x.Item2)
            .Take(top)
            .ToList();

    /// <summary>Mistura com o patch anterior quando o atual tem amostra pequena (seção 3.5).</summary>
    public static DraftPriors Blend(DraftPriors previous, DraftPriors current, double weight)
    {
        weight = Math.Clamp(weight, 0, 1);
        var prev = previous.Heroes.ToDictionary(h => h.HeroId);
        double Mix(double o, double c) => Math.Round(weight * c + (1 - weight) * o, 4);
        return current with
        {
            BlendWeight = weight,
            MatchCount = current.MatchCount + previous.MatchCount,
            Heroes = current.Heroes.Select(h => prev.TryGetValue(h.HeroId, out var p)
                ? h with
                {
                    BanRate = h.BanRate.Zip(p.BanRate, (c, o) => Mix(o, c)).ToArray(),
                    PickRate = h.PickRate.Zip(p.PickRate, (c, o) => Mix(o, c)).ToArray(),
                    FirstPickRate = Mix(p.FirstPickRate, h.FirstPickRate),
                }
                : h).ToList(),
        };
    }
}
