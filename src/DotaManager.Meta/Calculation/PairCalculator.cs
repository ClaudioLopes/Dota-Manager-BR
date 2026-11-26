using DotaManager.Domain.Meta;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Meta.Calculation;

/// <summary>Seções 3.2 e 3.3: counters e sinergias em log-odds, descontando a força esperada.</summary>
public static class PairCalculator
{
    public const int MinGames = 15;
    public const double StoreThreshold = 0.05;

    /// <summary>Counter(A,B) = logit((wins+10)/(games+20)) − (logit(WR_A) − logit(WR_B)).</summary>
    public static double Counter(int wins, int games, double wrA, double wrB)
    {
        if (games < MinGames) return 0;
        return MetaMath.Logit(MetaMath.Smoothed(wins, games, 10, 20)) - (MetaMath.Logit(wrA) - MetaMath.Logit(wrB));
    }

    /// <summary>Synergy(A,B) = logit((wins+10)/(games+20)) − (logit(WR_A) + logit(WR_B)).</summary>
    public static double Synergy(int wins, int games, double wrA, double wrB)
    {
        if (games < MinGames) return 0;
        return MetaMath.Logit(MetaMath.Smoothed(wins, games, 10, 20)) - (MetaMath.Logit(wrA) + MetaMath.Logit(wrB));
    }

    /// <summary>Counters de cada herói contra cada outro, a partir de /heroes/{id}/matchups.</summary>
    public static Dictionary<(int A, int B), double> Counters(
        IReadOnlyDictionary<int, IReadOnlyList<HeroMatchupDto>> matchups,
        IReadOnlyDictionary<int, double> wrPro)
    {
        var result = new Dictionary<(int, int), double>();
        foreach (var (heroA, list) in matchups)
        {
            if (!wrPro.TryGetValue(heroA, out var wrA)) continue;
            foreach (var m in list)
            {
                if (!wrPro.TryGetValue(m.HeroId, out var wrB)) continue;
                var c = Counter(m.Wins, m.GamesPlayed, wrA, wrB);
                if (Math.Abs(c) >= StoreThreshold) result[(heroA, m.HeroId)] = c;
            }
        }
        return result;
    }

    /// <summary>Sinergia de pares no mesmo time, a partir das partidas pro do explorer.</summary>
    public static Dictionary<(int A, int B), double> Synergies(
        IReadOnlyList<ProPlayerRow> rows,
        IReadOnlyDictionary<int, double> wrPro)
    {
        var counts = new Dictionary<(int, int), (int Wins, int Games)>();
        foreach (var team in ProMatchAnalyzer.Teams(rows))
        {
            var heroes = team.Players.Select(p => p.HeroId).OrderBy(h => h).ToArray();
            for (var i = 0; i < heroes.Length; i++)
            for (var j = i + 1; j < heroes.Length; j++)
            {
                var key = (heroes[i], heroes[j]);
                counts.TryGetValue(key, out var c);
                counts[key] = (c.Wins + (team.Won ? 1 : 0), c.Games + 1);
            }
        }

        var result = new Dictionary<(int, int), double>();
        foreach (var ((a, b), (wins, games)) in counts)
        {
            if (!wrPro.TryGetValue(a, out var wrA) || !wrPro.TryGetValue(b, out var wrB)) continue;
            var s = Synergy(wins, games, wrA, wrB);
            if (Math.Abs(s) >= StoreThreshold) result[(a, b)] = s;
        }
        return result;
    }

    /// <summary>Fallback heurístico por tags de role quando não há dados do explorer.</summary>
    public static double HeuristicSynergy(HeroMeta a, HeroMeta b)
    {
        double s = 0;
        s += Combo(a, b, "Initiator", "Nuker", 0.03);
        s += Combo(a, b, "Disabler", "Carry", 0.02);
        s += Combo(a, b, "Initiator", "Carry", 0.02);
        s += Combo(a, b, "Support", "Carry", 0.01);
        if (a.Roles.Contains("Carry") && b.Roles.Contains("Carry")) s -= 0.03;
        return s;
    }

    /// <summary>Monta a lista final de pares (A,B) com A ≠ B. Sinergia é gravada nas duas direções.</summary>
    public static List<HeroPair> Merge(
        IReadOnlyDictionary<(int A, int B), double> counters,
        IReadOnlyDictionary<(int A, int B), double> synergies)
    {
        var pairs = new Dictionary<(int, int), HeroPair>();
        HeroPair Get(int a, int b)
        {
            if (!pairs.TryGetValue((a, b), out var p))
                pairs[(a, b)] = p = new HeroPair { HeroA = a, HeroB = b };
            return p;
        }

        foreach (var ((a, b), c) in counters) Get(a, b).Counter = c;
        foreach (var ((a, b), s) in synergies)
        {
            Get(a, b).Synergy = s;
            Get(b, a).Synergy = s;
        }
        return pairs.Values.OrderBy(p => p.HeroA).ThenBy(p => p.HeroB).ToList();
    }

    private static double Combo(HeroMeta a, HeroMeta b, string r1, string r2, double value) =>
        (a.Roles.Contains(r1) && b.Roles.Contains(r2)) || (a.Roles.Contains(r2) && b.Roles.Contains(r1)) ? value : 0;
}
