using DotaManager.Domain.Meta;

namespace DotaManager.Meta.Calculation;

/// <summary>
/// Seção 3.5, item 4: no começo de um patch, mistura com o snapshot anterior.
/// Peso do patch novo = min(1, partidas pro do patch / 400).
/// </summary>
public static class SnapshotBlender
{
    public const int FullWeightMatches = 400;

    public static double WeightFor(int proMatchesInPatch) => Math.Min(1.0, proMatchesInPatch / (double)FullWeightMatches);

    public static MetaSnapshot Blend(MetaSnapshot previous, MetaSnapshot current, double weight)
    {
        weight = Math.Clamp(weight, 0, 1);
        var result = Clone(current);
        result.Source = weight >= 1 ? current.Source : "blend";
        result.BlendWeight = weight;
        if (weight >= 1) return result;

        var prevHeroes = previous.Heroes.ToDictionary(h => h.HeroId);
        foreach (var h in result.Heroes)
        {
            if (!prevHeroes.TryGetValue(h.HeroId, out var p)) continue; // herói novo: só o patch atual
            h.Presence = Mix(p.Presence, h.Presence);
            h.WrPro = Mix(p.WrPro, h.WrPro);
            h.WrHigh = Mix(p.WrHigh, h.WrHigh);
            h.CurveEarly = Mix(p.CurveEarly, h.CurveEarly);
            h.CurveMid = Mix(p.CurveMid, h.CurveMid);
            h.CurveLate = Mix(p.CurveLate, h.CurveLate);
            h.CurveFromData = h.CurveFromData || p.CurveFromData;
            h.PositionDistribution = h.PositionDistribution.Zip(p.PositionDistribution, (c, o) => Mix(o, c)).ToArray();
        }
        HeroPowerCalculator.ApplyScores(result.Heroes);

        var pairs = result.Pairs.ToDictionary(x => (x.HeroA, x.HeroB));
        foreach (var p in previous.Pairs)
        {
            if (!pairs.TryGetValue((p.HeroA, p.HeroB), out var c))
                pairs[(p.HeroA, p.HeroB)] = c = new HeroPair { HeroA = p.HeroA, HeroB = p.HeroB };
            c.Counter = Mix(p.Counter, c.Counter);
            c.Synergy = Mix(p.Synergy, c.Synergy);
        }
        // Pares só do atual: misturar com 0 do anterior.
        var inPrevious = previous.Pairs.Select(p => (p.HeroA, p.HeroB)).ToHashSet();
        foreach (var (key, c) in pairs)
        {
            if (inPrevious.Contains(key)) continue;
            c.Counter *= weight;
            c.Synergy *= weight;
        }
        result.Pairs = pairs.Values
            .Where(x => Math.Abs(x.Counter) >= PairCalculator.StoreThreshold / 2 || Math.Abs(x.Synergy) >= PairCalculator.StoreThreshold / 2)
            .OrderBy(x => x.HeroA).ThenBy(x => x.HeroB).ToList();
        return result;

        double Mix(double old, double cur) => weight * cur + (1 - weight) * old;
    }

    public static MetaSnapshot Clone(MetaSnapshot s) => new()
    {
        Id = 0,
        Patch = s.Patch,
        CreatedAt = s.CreatedAt,
        Source = s.Source,
        ProMatchCount = s.ProMatchCount,
        BlendWeight = s.BlendWeight,
        Heroes = s.Heroes.Select(h => new HeroMeta
        {
            HeroId = h.HeroId, Name = h.Name, ImgUrl = h.ImgUrl, IconUrl = h.IconUrl, Roles = [.. h.Roles],
            PrimaryAttr = h.PrimaryAttr, AttackType = h.AttackType, ProPick = h.ProPick, ProWin = h.ProWin, ProBan = h.ProBan,
            WrPro = h.WrPro, Presence = h.Presence, WrHigh = h.WrHigh, MetaScore = h.MetaScore, HeroPower = h.HeroPower,
            Tier = h.Tier, CurveEarly = h.CurveEarly, CurveMid = h.CurveMid, CurveLate = h.CurveLate,
            CurveFromData = h.CurveFromData, PositionDistribution = [.. h.PositionDistribution],
        }).ToList(),
        Pairs = s.Pairs.Select(p => new HeroPair { HeroA = p.HeroA, HeroB = p.HeroB, Counter = p.Counter, Synergy = p.Synergy }).ToList(),
    };
}
