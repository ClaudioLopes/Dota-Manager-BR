using DotaManager.Domain.Calibration;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Meta.RealData;

/// <summary>DESIGN.md 11.2: estatísticas de partidas reais que o SimRunner usa como meta.</summary>
public static class CalibrationTargetsCalculator
{
    public const int ComebackDeficit = 10_000;

    public static CalibrationTargets Compute(RealDataSet data, IReadOnlyList<RealDraft> drafts, DateTimeOffset now)
    {
        var valid = data.Matches.Where(m => m.RadiantWin is not null && m.Duration > 0).ToList();

        var durations = valid.Select(m => m.Duration / 60.0).ToList();
        var kills = valid.Where(m => m.RadiantScore is not null && m.DireScore is not null)
            .Select(m => (double)(m.RadiantScore!.Value + m.DireScore!.Value)).ToList();
        var gold10 = valid.Where(m => m.Gold10 is not null).Select(m => (double)m.Gold10!.Value).ToList();
        var roshan = valid.Where(m => m.FirstRoshan is not null).Select(m => m.FirstRoshan!.Value / 60.0).ToList();

        // Virada: quem estava N+ atrás aos 20 min e venceu.
        (int Wins, int Total) Comebacks(int deficit)
        {
            var behind = valid.Where(m => m.Gold20 is { } g && Math.Abs(g) >= deficit).ToList();
            return (behind.Count(m => m.Gold20 < 0 ? m.RadiantWin == true : m.RadiantWin == false), behind.Count);
        }
        var cb10 = Comebacks(ComebackDeficit);
        var cb5 = Comebacks(ComebackDeficit / 2);

        // First pick: time que fez o primeiro pick do draft venceu?
        var byId = valid.ToDictionary(m => m.MatchId);
        var fpGames = drafts.Where(d => byId.ContainsKey(d.MatchId)).ToList();
        var fpWins = fpGames.Count(d => (d.FirstPickTeam == 0) == byId[d.MatchId].RadiantWin);

        return new CalibrationTargets
        {
            GeneratedAt = now,
            Patches = data.Patches,
            MatchCount = valid.Count,
            DurationMin = Dist(durations, tolerance: 2.0),
            KillsPerMatch = Dist(kills, tolerance: 4.0),
            Gold10 = Dist(gold10, tolerance: 300),
            AbsGold10 = Dist(gold10.Select(Math.Abs).ToList(), tolerance: 400),
            ComebackRate10kAt20 = Rate(cb10.Wins, cb10.Total, tolerance: 0.03),
            ComebackRate5kAt20 = Rate(cb5.Wins, cb5.Total, tolerance: 0.04),
            FirstPickWinrate = Rate(fpWins, fpGames.Count, tolerance: 0.04),
            FirstRoshanMin = Dist(roshan, tolerance: 2.0),
            Under25MinRate = Rate(valid.Count(m => m.Duration < 25 * 60), valid.Count, tolerance: 0.04),
            RadiantWinrate = Rate(valid.Count(m => m.RadiantWin == true), valid.Count, tolerance: 0.04),
        };
    }

    private static DistributionTarget Dist(IReadOnlyList<double> v, double tolerance) => new()
    {
        Mean = Math.Round(Stats.Mean(v), 3),
        StdDev = Math.Round(Stats.StdDev(v), 3),
        P10 = Math.Round(Stats.Percentile(v, 0.10), 3),
        P90 = Math.Round(Stats.Percentile(v, 0.90), 3),
        Sample = v.Count,
        Tolerance = tolerance,
    };

    private static RateTarget Rate(int hits, int total, double tolerance) => new()
    {
        Value = total == 0 ? 0 : Math.Round(hits / (double)total, 4),
        Sample = total,
        Tolerance = tolerance,
    };
}
