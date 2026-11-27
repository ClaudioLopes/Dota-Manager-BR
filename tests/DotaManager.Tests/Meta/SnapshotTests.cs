using DotaManager.Domain.Meta;
using DotaManager.Meta;
using DotaManager.Meta.Calculation;

namespace DotaManager.Tests.Meta;

public class SnapshotTests
{
    private static MetaSnapshot Snap(string patch, params (int id, double presence, double curveLate)[] heroes)
    {
        var s = new MetaSnapshot
        {
            Patch = patch, Source = "test",
            Heroes = heroes.Select(h => new HeroMeta
            {
                HeroId = h.id, Name = $"H{h.id}", Presence = h.presence, WrPro = 0.5, WrHigh = 0.5, CurveLate = h.curveLate,
                PositionDistribution = [1, 0, 0, 0, 0],
            }).ToList(),
        };
        HeroPowerCalculator.ApplyScores(s.Heroes);
        return s;
    }

    [Theory]
    [InlineData(94, 0.235)]
    [InlineData(400, 1.0)]
    [InlineData(1000, 1.0)]
    [InlineData(0, 0.0)]
    public void PesoDoPatchNovo_ProporcionalAPartidas(int matches, double expected)
    {
        Assert.Equal(expected, SnapshotBlender.WeightFor(matches), 6);
    }

    [Fact]
    public void Mistura_InterpolaValores()
    {
        var old = Snap("7.41", (1, 1.0, 1.2), (2, 0.0, 1.0));
        var cur = Snap("7.42", (1, 0.0, 0.8), (2, 1.0, 1.0));
        cur.Pairs.Add(new HeroPair { HeroA = 1, HeroB = 2, Counter = 0.4 });
        old.Pairs.Add(new HeroPair { HeroA = 2, HeroB = 1, Counter = 0.2 });

        var blended = SnapshotBlender.Blend(old, cur, 0.25);

        var h1 = blended.FindHero(1)!;
        Assert.Equal(0.75, h1.Presence, 6);
        Assert.Equal(1.1, h1.CurveLate, 6);
        Assert.Equal("blend", blended.Source);
        Assert.Equal(0.1, blended.Pairs.Single(p => p.HeroA == 1).Counter, 6);  // só no atual: 0,25 × 0,4
        Assert.Equal(0.15, blended.Pairs.Single(p => p.HeroA == 2).Counter, 6); // só no anterior: 0,75 × 0,2
        Assert.True(h1.HeroPower > blended.FindHero(2)!.HeroPower); // tier recalculado após mistura
    }

    [Fact]
    public void RelatorioDePatch_Top5QueSubiramECairam()
    {
        var old = Snap("7.41", Enumerable.Range(1, 20).Select(i => (i, (double)i, 1.0)).ToArray());
        var cur = Snap("7.42", Enumerable.Range(1, 20).Select(i => (i, (double)(21 - i), 1.0)).ToArray());
        var report = PatchReport.Compare(old, cur);
        Assert.Equal(5, report.Risers.Count);
        Assert.Equal(5, report.Fallers.Count);
        Assert.Equal(1, report.Risers[0].HeroId);
        Assert.Equal(20, report.Fallers[0].HeroId);
        Assert.StartsWith("Patch 7.42: H1 subiu de D para S", report.Headline());
    }

    [Fact]
    public void RelatorioDePatch_HeroisNovosEImpactoNoElenco()
    {
        var old = Snap("7.41", Enumerable.Range(1, 20).Select(i => (i, (double)i, 1.0)).ToArray());
        var cur = Snap("7.42", Enumerable.Range(1, 21).Select(i => (i, (double)(21 - i), 1.0)).ToArray());
        var report = PatchReport.Compare(old, cur);
        Assert.Equal(["H21"], report.NewHeroes);
        Assert.Contains("Heróis novos: H21.", report.Body());

        var impact = report.RosterImpact([("Ana", [(1, true), (10, false)]), ("Bia", [(20, false)])]);
        Assert.Contains(impact, l => l.Contains("Ana (assinatura): H1 subiu"));
        Assert.Contains(impact, l => l.Contains("Bia: H20 caiu"));
        Assert.DoesNotContain(impact, l => l.Contains("H21"));
    }

    [Fact]
    public void Json_IdaEVolta()
    {
        var s = Snap("7.42", (1, 1.0, 1.2), (2, 0.0, 1.0));
        s.Pairs.Add(new HeroPair { HeroA = 1, HeroB = 2, Counter = 0.123456, Synergy = -0.1 });
        var back = MetaSnapshotJson.Deserialize(MetaSnapshotJson.Serialize(s));
        Assert.Equal("7.42", back.Patch);
        Assert.Equal(2, back.Heroes.Count);
        Assert.Equal(0.1235, back.Pairs[0].Counter, 6);
        Assert.Equal(s.Heroes[0].Tier, back.Heroes[0].Tier);
    }
}
