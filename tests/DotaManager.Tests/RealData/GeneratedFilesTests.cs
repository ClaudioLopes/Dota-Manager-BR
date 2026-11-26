using DotaManager.Domain.Calibration;
using DotaManager.Meta;
using DotaManager.Meta.RealData;

namespace DotaManager.Tests.RealData;

/// <summary>Critério de saída da Fase 1.5: os três arquivos existem e foram gerados com 300+ partidas.</summary>
public class GeneratedFilesTests
{
    [Fact]
    public async Task CalibrationTargets_Com300PartidasEValoresPlausiveis()
    {
        var t = await RealDataFiles.LoadAsync<CalibrationTargets>(TestPaths.Data("calibration-targets.json"));
        Assert.True(t.MatchCount >= 300, $"Só {t.MatchCount} partidas");
        Assert.InRange(t.DurationMin.Mean, 25, 55);
        Assert.True(t.DurationMin.P10 < t.DurationMin.Mean && t.DurationMin.Mean < t.DurationMin.P90);
        Assert.InRange(t.KillsPerMatch.Mean, 25, 90);
        Assert.InRange(t.FirstPickWinrate.Value, 0.4, 0.6);
        Assert.InRange(t.FirstRoshanMin.Mean, 10, 40);
        Assert.InRange(t.ComebackRate5kAt20.Value, 0, 0.5);
        Assert.True(t.ComebackRate10kAt20.Value <= t.ComebackRate5kAt20.Value);
        Assert.All(new[] { t.DurationMin.Tolerance, t.KillsPerMatch.Tolerance, t.FirstPickWinrate.Tolerance }, x => Assert.True(x > 0));
    }

    [Fact]
    public async Task DraftPriors_DoPatchDoSeedSeguemAOrdemDeDraft()
    {
        var seed = await MetaSnapshotJson.LoadAsync(TestPaths.Data("seed-meta.json"));
        var p = await RealDataFiles.LoadAsync<DraftPriors>(TestPaths.Data($"draft-priors-{seed.Patch}.json"));
        Assert.Equal(seed.Patch, p.Patch);
        Assert.True(p.MatchCount >= 300);
        Assert.True(p.DraftOrderAgreement > 0.95, $"Só {p.DraftOrderAgreement:P0} dos drafts seguem draft-order.json");
        Assert.Equal(seed.Heroes.Count, p.Heroes.Count);
        // Cada draft tem 7 bans na fase 1 e 1 first pick: as somas por herói têm de fechar.
        Assert.Equal(7.0, p.Heroes.Sum(h => h.BanRate[0]), 1);
        Assert.Equal(1.0, p.Heroes.Sum(h => h.FirstPickRate), 1);
        Assert.Equal(10.0, p.Heroes.Sum(h => h.TotalPickRate), 1);
    }

    [Fact]
    public async Task TeamStyles_TemPerfisDeVariosEstilos()
    {
        var s = await RealDataFiles.LoadAsync<TeamStyles>(TestPaths.Data("team-styles.json"));
        Assert.True(s.Profiles.Count >= 8, $"Só {s.Profiles.Count} perfis");
        Assert.True(s.Profiles.Select(p => p.Label).Distinct().Count() >= 3);
        Assert.Equal(s.Profiles.Count, s.Profiles.Select(p => p.Id).Distinct().Count());
        Assert.All(s.Profiles, p => Assert.InRange(p.EventWeights.Teamfight, 0.6, 1.6));
    }
}
