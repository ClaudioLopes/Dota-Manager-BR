using DotaManager.Meta.OpenDota;

namespace DotaManager.Meta.RealData;

/// <summary>Um passo da ordem de draft (data/draft-order.json). Team "A" = quem faz o first pick.</summary>
public sealed record DraftStep(int Phase, string Team, string Action)
{
    public string Code => Team + (Action == "pick" ? "P" : "B");
}

/// <summary>Draft de uma partida real, normalizado em relação ao time do first pick.</summary>
public sealed record RealDraft(long MatchId, int FirstPickTeam, IReadOnlyList<PickBanRow> Steps)
{
    /// <summary>Sequência como "AB AB BB ... AP BP", no mesmo formato de <see cref="DraftStep.Code"/>.</summary>
    public IReadOnlyList<string> Codes =>
        Steps.Select(s => (s.Team == FirstPickTeam ? "A" : "B") + (s.IsPick ? "P" : "B")).ToList();
}

/// <summary>Partidas reais de um ou mais patches, já baixadas.</summary>
public sealed record RealDataSet(
    IReadOnlyList<string> Patches,
    IReadOnlyList<RealMatchRow> Matches,
    IReadOnlyList<PickBanRow> PicksBans)
{
    /// <summary>Drafts Captain's Mode completos (24 passos, ord 0..23, com pelo menos 1 pick).</summary>
    public IReadOnlyList<RealDraft> CompleteDrafts(int expectedSteps)
    {
        var result = new List<RealDraft>();
        foreach (var g in PicksBans.GroupBy(p => p.MatchId))
        {
            var steps = g.OrderBy(p => p.Ord).ToList();
            if (steps.Count != expectedSteps) continue;
            if (!steps.Select(s => s.Ord).SequenceEqual(Enumerable.Range(0, expectedSteps))) continue;
            var firstPick = steps.FirstOrDefault(s => s.IsPick);
            if (firstPick is null) continue;
            result.Add(new RealDraft(g.Key, firstPick.Team, steps));
        }
        return result;
    }
}

public static class Stats
{
    public static double Mean(IReadOnlyList<double> v) => v.Count == 0 ? 0 : v.Average();

    public static double StdDev(IReadOnlyList<double> v)
    {
        if (v.Count < 2) return 0;
        var m = v.Average();
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
    }

    /// <summary>Percentil com interpolação linear (p entre 0 e 1).</summary>
    public static double Percentile(IReadOnlyList<double> v, double p)
    {
        if (v.Count == 0) return 0;
        var sorted = v.OrderBy(x => x).ToArray();
        var pos = p * (sorted.Length - 1);
        var lo = (int)Math.Floor(pos);
        var hi = (int)Math.Ceiling(pos);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }
}
