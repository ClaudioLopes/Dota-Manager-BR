using DotaManager.Domain.Calibration;
using DotaManager.Domain.Draft;
using DotaManager.Domain.Meta;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Draft;
using DotaManager.Simulation.Match;
using DotaManager.Simulation.Meta;
using DotaManager.Simulation.Players;
using DotaManager.Simulation.Random;

namespace DotaManager.Simulation.Calibration;

/// <summary>Um confronto pronto para simular: os dois times e, opcionalmente, herÃ³is fixos (sem draft).</summary>
public sealed record Matchup(MatchTeam A, MatchTeam B, int[]? FixedPicksA = null, int[]? FixedPicksB = null);

/// <summary>Resultado de uma partida do harness, do ponto de vista do time A.</summary>
public sealed record HarnessMatch(MatchResult Result, bool AIsRadiant, int FirstPickSide)
{
    public bool AWon => Result.Winner == (AIsRadiant ? 0 : 1);
}

/// <summary>
/// Roda partidas sem narraÃ§Ã£o para calibrar o motor (seÃ§Ã£o 7.8) e mede as mesmas estatÃ­sticas que o DataLab
/// mede nas partidas reais (seÃ§Ã£o 11.2). Lados e first pick sÃ£o sorteados em cada partida.
/// </summary>
public sealed class SimHarness(MetaContext meta, BalanceConfig balance, IReadOnlyList<DraftStep> order)
{
    public MetaContext Meta => meta;
    public BalanceConfig Balance => balance;

    public HarnessMatch Play(Matchup m, int seed)
    {
        var rng = new SeededRandom(seed);
        var aRadiant = rng.NextDouble() < 0.5;
        var firstPick = rng.Next(0, 2);
        var radiant = aRadiant ? m.A : m.B;
        var dire = aRadiant ? m.B : m.A;
        var draft = new DraftEngine(meta, balance.Draft, order, ToDraftTeam(radiant), ToDraftTeam(dire), firstPick);
        DraftResult result;
        if (m.FixedPicksA is not null && m.FixedPicksB is not null)
            result = aRadiant ? draft.Fixed(m.FixedPicksA, m.FixedPicksB) : draft.Fixed(m.FixedPicksB, m.FixedPicksA);
        else
            result = draft.RunToEnd(rng);

        var match = MatchEngine.Simulate(new MatchSetup
        {
            Radiant = radiant, Dire = dire, Draft = result, Seed = rng.Next(0, int.MaxValue), Narrate = false,
        }, meta, balance.Match);
        return new HarnessMatch(match, aRadiant, firstPick);
    }

    public IReadOnlyList<HarnessMatch> PlayMany(Func<int, Matchup> matchup, int count, int seed)
    {
        var results = new HarnessMatch[count];
        Parallel.For(0, count, i => results[i] = Play(matchup(seed + i), seed * 7919 + i));
        return results;
    }

    public static DraftTeam ToDraftTeam(MatchTeam t) => new()
    {
        Name = t.Name, Lineup = t.Lineup, CaptainSlot = t.CaptainSlot, MetaFamiliarity = t.MetaFamiliarity,
    };

    // ---------- Times sintÃ©ticos ----------

    /// <summary>Jogador com todos os atributos iguais e o pool com os melhores herÃ³is viÃ¡veis da posiÃ§Ã£o.</summary>
    public Player SyntheticPlayer(int position, double attributes, double fatigue = 0, double mastery = 70, int poolSize = 12)
    {
        var pool = Enumerable.Range(0, meta.Count)
            .Where(h => meta.IsViable(h, position))
            .OrderByDescending(h => meta.Positions[h, position - 1] * meta.Power[h])
            .Take(poolSize)
            .Select(h => new PlayerHero { HeroId = meta.HeroIds[h], Mastery = mastery })
            .ToList();
        return new Player
        {
            Nick = $"P{position}", Position = position, Age = 22, Attributes = new PlayerAttributes(attributes),
            Potential = attributes, Fatigue = fatigue, HeroPool = pool,
        };
    }

    public MatchTeam SyntheticTeam(string name, double attributes, double fatigue = 0, double teamplay = 60) => new()
    {
        Name = name,
        Lineup = Enumerable.Range(1, 5).Select(p => SyntheticPlayer(p, attributes, fatigue)).ToList(),
        Teamplay = teamplay,
    };

    /// <summary>Melhores herÃ³is de um tier, um por posiÃ§Ã£o (para o cenÃ¡rio "draft S contra C").</summary>
    public int[] TierPicks(HeroTier tier)
    {
        var used = new HashSet<int>();
        var picks = new int[5];
        for (var pos = 1; pos <= 5; pos++)
        {
            var best = Enumerable.Range(0, meta.Count)
                .Where(h => meta.Tiers[h] == tier && !used.Contains(h) && meta.IsViable(h, pos))
                .OrderByDescending(h => meta.Positions[h, pos - 1])
                .DefaultIfEmpty(-1).First();
            if (best < 0)
                best = Enumerable.Range(0, meta.Count).Where(h => meta.Tiers[h] == tier && !used.Contains(h))
                    .OrderByDescending(h => meta.Positions[h, pos - 1]).First();
            picks[pos - 1] = best;
            used.Add(best);
        }
        return picks;
    }

    /// <summary>Time de liga "realista": jogadores gerados pelos arquÃ©tipos, forÃ§a e estilo variados.</summary>
    public static MatchTeam LeagueTeam(PlayerGenerator generator, IRandomSource rng, string name, TeamStyles? styles)
    {
        var shift = rng.NextGaussian(0, 1.2);
        var lineup = Enumerable.Range(1, 5)
            .Select(p =>
            {
                var player = generator.Generate(rng, new GenerationOptions { Position = p, QualityShift = shift });
                player.Fatigue = 50 * rng.NextDouble();
                return player;
            })
            .ToList();
        var captain = Enumerable.Range(0, 5).MaxBy(s => lineup[s].Attributes[Domain.Players.Attribute.DraftIq] + lineup[s].Attributes[Domain.Players.Attribute.Leadership]);
        var style = styles is { Profiles.Count: > 0 } ? styles.Profiles[rng.Next(0, styles.Profiles.Count)].EventWeights : new EventWeights();
        return new MatchTeam
        {
            Name = name, Lineup = lineup, CaptainSlot = captain, Teamplay = 40 + 40 * rng.NextDouble(),
            MetaFamiliarity = 50 + 40 * rng.NextDouble(), Style = style,
        };
    }
}

/// <summary>As estatÃ­sticas de calibration-targets.json medidas nas partidas simuladas.</summary>
public sealed record SimStats(
    int Matches, double DurationMean, double DurationP10, double DurationP90, double KillsMean, double KillsSd,
    double Gold10Sd, double AbsGold10Mean, double Comeback10k, int Comeback10kN, double Comeback5k, int Comeback5kN,
    double FirstPickWinrate, double FirstRoshanMean, double Under25Rate, double RadiantWinrate)
{
    public static SimStats From(IReadOnlyList<HarnessMatch> matches)
    {
        var r = matches.Select(m => m.Result).ToList();
        var dur = r.Select(x => x.DurationMin).ToList();
        var kills = r.Select(x => (double)x.TotalKills).ToList();
        var g10 = r.Select(x => x.Gold10).ToList();
        (double Rate, int N) Comeback(double deficit)
        {
            var behind = r.Where(x => x.Gold20 is { } g && Math.Abs(g) >= deficit).ToList();
            var wins = behind.Count(x => x.Gold20 < 0 ? x.Winner == 0 : x.Winner == 1);
            return (behind.Count == 0 ? 0 : wins / (double)behind.Count, behind.Count);
        }
        var c10 = Comeback(10_000);
        var c5 = Comeback(5_000);
        var rosh = r.Where(x => x.FirstRoshanMin is not null).Select(x => x.FirstRoshanMin!.Value).ToList();
        return new SimStats(
            r.Count, dur.Average(), Percentile(dur, 0.1), Percentile(dur, 0.9), kills.Average(), Sd(kills),
            Sd(g10), g10.Average(Math.Abs), c10.Rate, c10.N, c5.Rate, c5.N,
            matches.Count(m => m.Result.Winner == m.FirstPickSide) / (double)matches.Count,
            rosh.Count == 0 ? 0 : rosh.Average(), dur.Count(d => d < 25) / (double)dur.Count,
            r.Count(x => x.Winner == 0) / (double)r.Count);
    }

    /// <summary>Compara com as metas reais; cada linha diz o valor simulado, o real e se passou.</summary>
    public IReadOnlyList<TargetCheck> Compare(CalibrationTargets t) =>
    [
        new("DuraÃ§Ã£o mÃ©dia (min)", DurationMean, t.DurationMin.Mean, t.DurationMin.Tolerance),
        new("DuraÃ§Ã£o p10 (min)", DurationP10, t.DurationMin.P10, t.DurationMin.Tolerance * 1.5),
        new("DuraÃ§Ã£o p90 (min)", DurationP90, t.DurationMin.P90, t.DurationMin.Tolerance * 1.5),
        new("Kills por partida", KillsMean, t.KillsPerMatch.Mean, t.KillsPerMatch.Tolerance),
        new("Desvio de kills", KillsSd, t.KillsPerMatch.StdDev, t.KillsPerMatch.Tolerance),
        new("Desvio do ouro aos 10", Gold10Sd, t.Gold10.StdDev, t.AbsGold10.Tolerance),
        new("|Ouro aos 10| mÃ©dio", AbsGold10Mean, t.AbsGold10.Mean, t.AbsGold10.Tolerance),
        new("Virada 5k+ atrÃ¡s aos 20", Comeback5k, t.ComebackRate5kAt20.Value, t.ComebackRate5kAt20.Tolerance),
        new("Virada 10k+ atrÃ¡s aos 20", Comeback10k, t.ComebackRate10kAt20.Value, t.ComebackRate10kAt20.Tolerance),
        new("Winrate do first pick", FirstPickWinrate, t.FirstPickWinrate.Value, t.FirstPickWinrate.Tolerance),
        new("1Âº Roshan (min)", FirstRoshanMean, t.FirstRoshanMin.Mean, t.FirstRoshanMin.Tolerance),
        new("Partidas < 25 min", Under25Rate, t.Under25MinRate.Value, t.Under25MinRate.Tolerance),
    ];

    private static double Sd(IReadOnlyList<double> v)
    {
        var m = v.Average();
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / Math.Max(1, v.Count - 1));
    }

    private static double Percentile(IReadOnlyList<double> v, double p)
    {
        var s = v.OrderBy(x => x).ToArray();
        var pos = p * (s.Length - 1);
        var lo = (int)Math.Floor(pos);
        var hi = (int)Math.Ceiling(pos);
        return s[lo] + (s[hi] - s[lo]) * (pos - lo);
    }
}

public sealed record TargetCheck(string Name, double Simulated, double Real, double Tolerance)
{
    public bool Passed => Math.Abs(Simulated - Real) <= Tolerance;
}

/// <summary>CenÃ¡rio da seÃ§Ã£o 7.8: winrate do time A tem de cair na faixa.</summary>
public sealed record ScenarioCheck(string Name, double WinrateA, double Min, double Max, double? Extra = null)
{
    public bool Passed => WinrateA >= Min && WinrateA <= Max;
}
