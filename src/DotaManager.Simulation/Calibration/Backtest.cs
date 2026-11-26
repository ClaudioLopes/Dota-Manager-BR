using DotaManager.Simulation.Match;

namespace DotaManager.Simulation.Calibration;

/// <summary>Uma partida real com o draft conhecido (HeroId dos 5 de cada lado) e o resultado.</summary>
public sealed record RealGame(long MatchId, int[] RadiantHeroes, int[] DireHeroes, bool RadiantWin, int FirstPickSide = 0);

public sealed record BacktestBucket(double From, double To, int Games, double Predicted, double Actual);

public sealed record BacktestReport(int Games, int SimsPerGame, double Accuracy, double Brier, double BaselineBrier,
    IReadOnlyList<BacktestBucket> Calibration)
{
    /// <summary>Meta da seção 11.5: acerto entre 52% e 62%.</summary>
    public bool Passed => Accuracy is >= 0.52 and <= 0.62;
}

/// <summary>
/// Seção 11.5: dois times fictícios idênticos, o draft real da partida, N simulações e a chance prevista do Radiant
/// comparada com o resultado real (acerto, Brier e curva de calibração).
/// </summary>
public static class Backtest
{
    public static BacktestReport Run(SimHarness harness, IReadOnlyList<RealGame> games, int sims, double attributes = 12, int seed = 1)
    {
        var meta = harness.Meta;
        var predicted = new double[games.Count];
        Parallel.For(0, games.Count, g =>
        {
            var game = games[g];
            var radiant = AssignPositions(meta, game.RadiantHeroes);
            var dire = AssignPositions(meta, game.DireHeroes);
            if (radiant is null || dire is null) { predicted[g] = double.NaN; return; }

            // Mesmos jogadores dos dois lados, com domínio igual em qualquer herói.
            var a = Identical(harness, "Radiant", attributes);
            var b = Identical(harness, "Dire", attributes);
            var wins = 0;
            for (var s = 0; s < sims; s++)
            {
                var draft = new Draft.DraftEngine(meta, harness.Balance.Draft, [], SimHarness.ToDraftTeam(a), SimHarness.ToDraftTeam(b), game.FirstPickSide)
                    .Fixed(radiant, dire);
                var r = MatchEngine.Simulate(new MatchSetup
                {
                    Radiant = a, Dire = b, Draft = draft, Seed = seed * 104729 + g * 7919 + s, Narrate = false,
                }, meta, harness.Balance.Match);
                if (r.Winner == 0) wins++;
            }
            predicted[g] = wins / (double)sims;
        });

        var valid = Enumerable.Range(0, games.Count).Where(i => !double.IsNaN(predicted[i])).ToList();
        var correct = valid.Count(i => (predicted[i] >= 0.5) == games[i].RadiantWin && predicted[i] != 0.5);
        var ties = valid.Count(i => predicted[i] == 0.5);
        var accuracy = (correct + ties * 0.5) / valid.Count;
        var brier = valid.Average(i => Math.Pow(predicted[i] - (games[i].RadiantWin ? 1 : 0), 2));
        var baseRate = valid.Average(i => games[i].RadiantWin ? 1.0 : 0.0);
        var baseline = valid.Average(i => Math.Pow(baseRate - (games[i].RadiantWin ? 1 : 0), 2));

        var buckets = new List<BacktestBucket>();
        for (var b = 0; b < 10; b++)
        {
            var lo = b / 10.0;
            var hi = lo + 0.1;
            var inBucket = valid.Where(i => predicted[i] >= lo && (predicted[i] < hi || (b == 9 && predicted[i] <= 1))).ToList();
            if (inBucket.Count == 0) continue;
            buckets.Add(new BacktestBucket(lo, hi, inBucket.Count, inBucket.Average(i => predicted[i]),
                inBucket.Average(i => games[i].RadiantWin ? 1.0 : 0.0)));
        }
        return new BacktestReport(valid.Count, sims, accuracy, brier, baseline, buckets);
    }

    private static MatchTeam Identical(SimHarness harness, string name, double attributes)
    {
        var meta = harness.Meta;
        var lineup = Enumerable.Range(1, 5).Select(p =>
        {
            var player = harness.SyntheticPlayer(p, attributes, poolSize: 0);
            player.HeroPool = Enumerable.Range(0, meta.Count)
                .Select(h => new Domain.Players.PlayerHero { HeroId = meta.HeroIds[h], Mastery = 70 }).ToList();
            return player;
        }).ToList();
        return new MatchTeam { Name = name, Lineup = lineup };
    }

    /// <summary>Distribui os 5 heróis nas posições que maximizam o produto das frequências reais (120 permutações).</summary>
    public static int[]? AssignPositions(Meta.MetaContext meta, int[] heroIds)
    {
        var idx = heroIds.Select(meta.IndexOf).ToArray();
        if (idx.Length != 5 || idx.Any(i => i < 0)) return null;
        int[]? best = null;
        var bestScore = double.NegativeInfinity;
        foreach (var perm in Permutations([0, 1, 2, 3, 4]))
        {
            double score = 0;
            for (var pos = 0; pos < 5; pos++) score += Math.Log(0.01 + meta.Positions[idx[perm[pos]], pos]);
            if (score > bestScore)
            {
                bestScore = score;
                best = perm.Select(k => idx[k]).ToArray();
            }
        }
        return best;
    }

    private static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length == 1) { yield return items; yield break; }
        for (var i = 0; i < items.Length; i++)
        {
            var rest = items.Where((_, j) => j != i).ToArray();
            foreach (var p in Permutations(rest)) yield return [items[i], .. p];
        }
    }
}
