using DotaManager.Domain.Calibration;
using DotaManager.Domain.Meta;
using DotaManager.Meta.Calculation;

namespace DotaManager.Meta.RealData;

/// <summary>
/// DESIGN.md 11.4: perfis de estilo medidos em times reais e gravados sem nome nem ID.
/// Cada time com pelo menos <see cref="MinMatches"/> partidas vira um perfil, usando as mais recentes.
/// </summary>
public static class TeamStyleCalculator
{
    public const int MinMatches = 20;
    public const double LateCurveThreshold = 1.05;

    public static TeamStyles Compute(RealDataSet data, IReadOnlyList<HeroMeta> heroes, DateTimeOffset now)
    {
        var heroById = heroes.ToDictionary(h => h.HeroId);
        var picksByMatch = data.PicksBans.Where(p => p.IsPick).GroupBy(p => p.MatchId).ToDictionary(g => g.Key, g => g.ToList());

        // Cada partida aparece uma vez por time (Radiant = team 0, Dire = team 1 em picks_bans).
        var appearances = data.Matches
            .Where(m => m.RadiantWin is not null && m.RadiantScore is not null && m.DireScore is not null && m.Duration > 0)
            .SelectMany(m => new[] { (Team: m.RadiantTeamId, Side: 0, Match: m), (Team: m.DireTeamId, Side: 1, Match: m) })
            .Where(a => a.Team is > 0)
            .GroupBy(a => a.Team!.Value)
            .Where(g => g.Count() >= MinMatches)
            .ToList();

        var metrics = new List<TeamStyleMetrics>();
        foreach (var team in appearances)
        {
            var recent = team.OrderByDescending(a => a.Match.MatchId).Take(MinMatches).ToList();
            var picks = recent
                .SelectMany(a => picksByMatch.TryGetValue(a.Match.MatchId, out var p) ? p.Where(x => x.Team == a.Side) : [])
                .Select(p => p.HeroId)
                .ToList();
            var known = picks.Where(heroById.ContainsKey).Select(id => heroById[id]).ToList();
            metrics.Add(new TeamStyleMetrics
            {
                AvgDurationMin = Math.Round(recent.Average(a => a.Match.Duration / 60.0), 2),
                KillsPerMin = Math.Round(recent.Average(a => (a.Match.RadiantScore!.Value + a.Match.DireScore!.Value) / (a.Match.Duration / 60.0)), 3),
                HeroPoolSize = picks.Distinct().Count(),
                PushHeroRate = known.Count == 0 ? 0 : Math.Round(known.Count(h => h.Roles.Contains("Pusher")) / (double)known.Count, 3),
                LateHeroRate = known.Count == 0 ? 0 : Math.Round(known.Count(h => h.CurveLate >= LateCurveThreshold) / (double)known.Count, 3),
            });
        }

        // Ordem estável e sem relação com o time de origem.
        metrics = metrics.OrderBy(m => m.AvgDurationMin).ThenBy(m => m.KillsPerMin).ToList();

        var zDur = MetaMath.ZScores(metrics.Select(m => m.AvgDurationMin).ToList());
        var zKills = MetaMath.ZScores(metrics.Select(m => m.KillsPerMin).ToList());
        var zPool = MetaMath.ZScores(metrics.Select(m => (double)m.HeroPoolSize).ToList());
        var zPush = MetaMath.ZScores(metrics.Select(m => m.PushHeroRate).ToList());
        var zLate = MetaMath.ZScores(metrics.Select(m => m.LateHeroRate).ToList());

        var profiles = metrics.Select((m, i) => new TeamStyleProfile
        {
            Id = $"style-{i + 1:00}",
            Label = Label(zDur[i], zKills[i], zPush[i], zLate[i]),
            Metrics = m,
            EventWeights = new EventWeights
            {
                Teamfight = W(zKills[i]),
                Push = W(zPush[i] - 0.5 * zDur[i]),
                PickOff = W(0.5 * zKills[i] - 0.5 * zDur[i]),
                Farm = W(zLate[i] + 0.5 * zDur[i]),
                Roshan = W(0.5 * zDur[i]),
            },
            DraftPushBias = Math.Round(zPush[i], 3),
            DraftLateBias = Math.Round(zLate[i], 3),
            DraftPoolBreadth = Math.Round(zPool[i], 3),
        }).ToList();

        return new TeamStyles { GeneratedAt = now, Patches = data.Patches, MinMatchesPerTeam = MinMatches, Profiles = profiles };
    }

    /// <summary>Multiplicador de peso: 1 + 0,15 × z, limitado a [0,6; 1,6].</summary>
    public static double W(double z) => Math.Round(Math.Clamp(1 + 0.15 * z, 0.6, 1.6), 3);

    public static string Label(double zDuration, double zKills, double zPush, double zLate)
    {
        if (zPush > 0.5 && zDuration < 0) return "push";
        if (zLate > 0.5 && zDuration > 0.3) return "late game";
        if (zKills > 0.5) return "luta";
        return "equilibrado";
    }
}
