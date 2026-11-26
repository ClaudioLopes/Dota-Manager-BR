using DotaManager.Domain.Draft;
using DotaManager.Domain.Calibration;
using DotaManager.Domain.Meta;
using DotaManager.Meta.OpenDota;
using DotaManager.Meta.RealData;

namespace DotaManager.Tests.RealData;

public class RealDataTests
{
    private static readonly IReadOnlyList<DraftStep> Order =
        RealDataFiles.LoadDraftOrderAsync(TestPaths.Data("draft-order.json")).GetAwaiter().GetResult();

    /// <summary>Draft que segue a ordem oficial. firstPickTeam é 0 (Radiant) ou 1 (Dire).</summary>
    private static List<PickBanRow> Draft(long matchId, int firstPickTeam, int heroOffset = 0) =>
        Order.Select((s, i) => new PickBanRow
        {
            MatchId = matchId, Ord = i, IsPick = s.Action == "pick",
            Team = s.Team == "A" ? firstPickTeam : 1 - firstPickTeam, HeroId = i + 1 + heroOffset,
        }).ToList();

    private static RealMatchRow Match(long id, bool radiantWin, int durationMin = 40, int? gold20 = null,
        long? radiantTeam = null, long? direTeam = null, int kills = 50) => new()
    {
        MatchId = id, RadiantWin = radiantWin, Duration = durationMin * 60, RadiantScore = kills / 2, DireScore = kills - kills / 2,
        Gold10 = 1000, Gold20 = gold20, FirstRoshan = 20 * 60, RadiantTeamId = radiantTeam, DireTeamId = direTeam,
    };

    private static List<HeroMeta> Heroes(int n) => Enumerable.Range(1, n).Select(i => new HeroMeta
    {
        HeroId = i, Name = $"H{i}", Roles = i % 2 == 0 ? ["Pusher"] : ["Carry"], CurveLate = i % 2 == 0 ? 0.9 : 1.2,
    }).ToList();

    [Fact]
    public void DraftOrder_Tem24Passos()
    {
        Assert.Equal(24, Order.Count);
        Assert.Equal("AB", Order[0].Code);
        Assert.Equal("AP", Order[7].Code);
        Assert.Equal(3, Order[^1].Phase);
    }

    [Fact]
    public void DraftsCompletos_DescartaIncompletosENormalizaPeloFirstPick()
    {
        var pb = Draft(1, firstPickTeam: 1).Concat(Draft(2, 0).Take(20)).ToList();
        var drafts = new RealDataSet(["7.42"], [], pb).CompleteDrafts(Order.Count);
        var d = Assert.Single(drafts);
        Assert.Equal(1, d.FirstPickTeam);
        Assert.Equal(Order.Select(s => s.Code), d.Codes);
        Assert.Equal(1.0, DraftPriorsCalculator.Agreement(drafts, Order));
    }

    [Fact]
    public void Priors_FrequenciaPorFaseEFirstPick()
    {
        var pb = Draft(1, 0).Concat(Draft(2, 1)).ToList();
        var drafts = new RealDataSet(["7.42"], [], pb).CompleteDrafts(Order.Count);
        var priors = DraftPriorsCalculator.Compute("7.42", drafts, Order, Heroes(30), DateTimeOffset.UnixEpoch);

        Assert.Equal(2, priors.MatchCount);
        var h1 = priors.Heroes.Single(h => h.HeroId == 1);  // ord 0: ban na fase 1 nos dois drafts
        Assert.Equal([1.0, 0, 0], h1.BanRate);
        var h8 = priors.Heroes.Single(h => h.HeroId == 8);  // ord 7: primeiro pick
        Assert.Equal(1.0, h8.PickRate[0]);
        Assert.Equal(1.0, h8.FirstPickRate);
        var h24 = priors.Heroes.Single(h => h.HeroId == 24); // ord 23: pick da fase 3
        Assert.Equal(1.0, h24.PickRate[2]);
        Assert.Equal(0, priors.Heroes.Single(h => h.HeroId == 30).TotalPickRate);
    }

    [Fact]
    public void Priors_MisturaComPatchAnterior()
    {
        var prev = new DraftPriors { Patch = "7.41", MatchCount = 100, Heroes = [new HeroDraftPrior { HeroId = 1, BanRate = [1, 0, 0], FirstPickRate = 0.4 }] };
        var cur = new DraftPriors { Patch = "7.42", MatchCount = 20, Heroes = [new HeroDraftPrior { HeroId = 1, BanRate = [0, 0, 0], FirstPickRate = 0 }] };
        var b = DraftPriorsCalculator.Blend(prev, cur, 0.25);
        Assert.Equal("7.42", b.Patch);
        Assert.Equal(0.75, b.Heroes[0].BanRate[0], 6);
        Assert.Equal(0.3, b.Heroes[0].FirstPickRate, 6);
        Assert.Equal(0.25, b.BlendWeight);
    }

    [Fact]
    public void Calibracao_ViradaFirstPickEDuracao()
    {
        var matches = new List<RealMatchRow>
        {
            Match(1, radiantWin: true, 20, gold20: -12_000),  // Radiant atrás 12k e venceu: virada
            Match(2, radiantWin: true, 30, gold20: 11_000),   // Dire atrás e perdeu
            Match(3, radiantWin: false, 40, gold20: 6_000),   // Dire atrás 6k e venceu: virada só na conta de 5k
            Match(4, radiantWin: false, 50, gold20: 500),
        };
        var pb = Draft(1, 0).Concat(Draft(2, 0)).Concat(Draft(3, 1)).Concat(Draft(4, 0)).ToList();
        var data = new RealDataSet(["7.42"], matches, pb);
        var t = CalibrationTargetsCalculator.Compute(data, data.CompleteDrafts(Order.Count), DateTimeOffset.UnixEpoch);

        Assert.Equal(4, t.MatchCount);
        Assert.Equal(35, t.DurationMin.Mean, 6);
        Assert.Equal(0.5, t.ComebackRate10kAt20.Value);
        Assert.Equal(2, t.ComebackRate10kAt20.Sample);
        Assert.Equal(2.0 / 3.0, t.ComebackRate5kAt20.Value, 3);
        // First pick: jogo 1 Radiant (venceu), 2 Radiant (venceu), 3 Dire (venceu), 4 Radiant (perdeu)
        Assert.Equal(0.75, t.FirstPickWinrate.Value);
        Assert.Equal(0.25, t.Under25MinRate.Value);
        Assert.Equal(20, t.FirstRoshanMin.Mean, 6);
    }

    [Fact]
    public void Percentil_ComInterpolacao()
    {
        Assert.Equal(1.9, Stats.Percentile([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], 0.1), 6);
        Assert.Equal(9.1, Stats.Percentile([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], 0.9), 6);
    }

    [Fact]
    public void Estilos_SoTimesCom20PartidasESemIdentificacao()
    {
        var matches = new List<RealMatchRow>();
        var pb = new List<PickBanRow>();
        for (var i = 0; i < 25; i++)
        {
            // Time 100: jogos curtos e sangrentos. Time 200: jogos longos. Time 300: só 5 jogos.
            matches.Add(Match(i, i % 2 == 0, durationMin: 28, radiantTeam: 100, direTeam: 999 + i, kills: 70));
            matches.Add(Match(1000 + i, i % 2 == 0, durationMin: 52, radiantTeam: 200, direTeam: 2000 + i, kills: 35));
            pb.AddRange(Draft(i, 0));
            pb.AddRange(Draft(1000 + i, 0, heroOffset: 1));
        }
        for (var i = 0; i < 5; i++) matches.Add(Match(5000 + i, true, radiantTeam: 300, direTeam: 301));

        var styles = TeamStyleCalculator.Compute(new RealDataSet(["7.42"], matches, pb), Heroes(40), DateTimeOffset.UnixEpoch);

        Assert.Equal(2, styles.Profiles.Count);
        Assert.Equal(["style-01", "style-02"], styles.Profiles.Select(p => p.Id));
        var fast = styles.Profiles[0];
        var slow = styles.Profiles[1];
        Assert.Equal(28, fast.Metrics.AvgDurationMin, 6);
        Assert.True(fast.EventWeights.Teamfight > slow.EventWeights.Teamfight);
        Assert.True(slow.EventWeights.Farm > fast.EventWeights.Farm);

        var json = System.Text.Json.JsonSerializer.Serialize(styles, DotaManager.Meta.MetaSnapshotJson.Options);
        Assert.DoesNotContain("teamId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"100\"", json);
    }

    [Theory]
    [InlineData(10, 1.6)]
    [InlineData(-10, 0.6)]
    [InlineData(1, 1.15)]
    public void PesoDeEvento_Limitado(double z, double expected) => Assert.Equal(expected, TeamStyleCalculator.W(z), 6);

    [Fact]
    public void Rotulo_DeEstilo()
    {
        Assert.Equal("push", TeamStyleCalculator.Label(-0.5, 0, 1, 0));
        Assert.Equal("late game", TeamStyleCalculator.Label(1, 0, 0, 1));
        Assert.Equal("luta", TeamStyleCalculator.Label(0, 1, 0, 0));
        Assert.Equal("equilibrado", TeamStyleCalculator.Label(0, 0, 0, 0));
    }

    [Theory]
    [InlineData("7.42", "7.41")]
    [InlineData("7.10", "7.09")]
    public void PatchAnterior(string patch, string expected) => Assert.Equal(expected, RealDataService.PreviousPatchName(patch));
}
