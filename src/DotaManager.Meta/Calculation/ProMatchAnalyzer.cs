using DotaManager.Domain.Meta;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Meta.Calculation;

/// <summary>Um lado (Radiant ou Dire) de uma partida pro.</summary>
public sealed record ProTeam(long MatchId, bool Radiant, bool Won, int DurationSec, IReadOnlyList<ProPlayerRow> Players);

/// <summary>Deriva posições 1–5 (seção 3.4) e curvas de potência (seção 7.2) das partidas pro.</summary>
public static class ProMatchAnalyzer
{
    public const int EarlyMaxSec = 25 * 60;
    public const int MidMaxSec = 40 * 60;
    public const int MinGamesForCurve = 30;
    public const int MinGamesForPositions = 10;

    /// <summary>Agrupa as linhas em times completos (5 jogadores, resultado conhecido).</summary>
    public static IEnumerable<ProTeam> Teams(IReadOnlyList<ProPlayerRow> rows)
    {
        foreach (var match in rows.GroupBy(r => r.MatchId))
        {
            var first = match.First();
            if (first.RadiantWin is not bool radiantWin) continue;
            foreach (var side in match.GroupBy(r => r.IsRadiant))
            {
                var players = side.ToList();
                if (players.Count != 5) continue;
                yield return new ProTeam(match.Key, side.Key, side.Key == radiantWin, first.Duration, players);
            }
        }
    }

    /// <summary>
    /// Posição de cada jogador do time pela lane (lane_role: 1 safe, 2 mid, 3 off) e pelo GPM dentro da lane:
    /// mid = pos 2; na safe, quem farmou mais é pos 1 e o outro pos 5; na off, quem farmou mais é pos 3 e o outro pos 4.
    /// Ordenar os 4 só por GPM erra quando o offlaner farma mais que o carry (Spectre e PA viravam "pos 3").
    /// Se as lanes não formam 1-2-2 (trilane, jungle), cai no ranking por GPM. Retorna null se faltar GPM.
    /// </summary>
    public static Dictionary<int, int>? AssignPositions(IReadOnlyList<ProPlayerRow> team)
    {
        if (team.Count != 5 || team.Any(p => p.GoldPerMin is null)) return null;
        var byLane = team.GroupBy(p => p.LaneRole ?? 0).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.GoldPerMin).ToList());
        if (byLane.TryGetValue(1, out var safe) && safe.Count == 2
            && byLane.TryGetValue(2, out var midLane) && midLane.Count == 1
            && byLane.TryGetValue(3, out var off) && off.Count == 2)
        {
            return new Dictionary<int, int>
            {
                [safe[0].PlayerSlot] = 1, [safe[1].PlayerSlot] = 5,
                [midLane[0].PlayerSlot] = 2,
                [off[0].PlayerSlot] = 3, [off[1].PlayerSlot] = 4,
            };
        }
        return AssignByGpm(team);
    }

    private static Dictionary<int, int> AssignByGpm(IReadOnlyList<ProPlayerRow> team)
    {
        var mid = team.Where(p => p.LaneRole == 2).OrderByDescending(p => p.GoldPerMin).FirstOrDefault();
        var result = new Dictionary<int, int>();
        var others = team.Where(p => !ReferenceEquals(p, mid)).OrderByDescending(p => p.GoldPerMin).ToList();
        if (mid is null)
        {
            // Sem mid identificado: ordena os 5 por GPM, o segundo vira pos 2.
            var all = team.OrderByDescending(p => p.GoldPerMin).ToList();
            int[] order = [1, 2, 3, 4, 5];
            for (var i = 0; i < 5; i++) result[all[i].PlayerSlot] = order[i];
            return result;
        }
        result[mid.PlayerSlot] = 2;
        int[] rest = [1, 3, 4, 5];
        for (var i = 0; i < 4; i++) result[others[i].PlayerSlot] = rest[i];
        return result;
    }

    public static Dictionary<int, double[]> PositionDistributions(IReadOnlyList<ProPlayerRow> rows)
    {
        var counts = new Dictionary<int, int[]>();
        foreach (var team in Teams(rows))
        {
            var pos = AssignPositions(team.Players);
            if (pos is null) continue;
            foreach (var p in team.Players)
            {
                if (!counts.TryGetValue(p.HeroId, out var c)) counts[p.HeroId] = c = new int[5];
                c[pos[p.PlayerSlot] - 1]++;
            }
        }

        return counts
            .Where(kv => kv.Value.Sum() >= MinGamesForPositions)
            .ToDictionary(kv => kv.Key, kv =>
            {
                var total = (double)kv.Value.Sum();
                return kv.Value.Select(c => c / total).ToArray();
            });
    }

    /// <summary>
    /// Winrate do herói por faixa de duração (&lt; 25, 25–40, &gt; 40 min), suavizado, e normalizado
    /// em torno de 1,0: curva = 1 + 2 × (WR_faixa − WR_geral), limitada a [0,75; 1,25].
    /// </summary>
    public static Dictionary<int, (double Early, double Mid, double Late)> Curves(IReadOnlyList<ProPlayerRow> rows)
    {
        var stats = new Dictionary<int, int[]>(); // [winsE, gamesE, winsM, gamesM, winsL, gamesL]
        foreach (var team in Teams(rows))
        {
            var bucket = team.DurationSec < EarlyMaxSec ? 0 : team.DurationSec <= MidMaxSec ? 1 : 2;
            foreach (var p in team.Players)
            {
                if (!stats.TryGetValue(p.HeroId, out var s)) stats[p.HeroId] = s = new int[6];
                s[bucket * 2] += team.Won ? 1 : 0;
                s[bucket * 2 + 1]++;
            }
        }

        var result = new Dictionary<int, (double, double, double)>();
        foreach (var (hero, s) in stats)
        {
            var games = s[1] + s[3] + s[5];
            if (games < MinGamesForCurve) continue;
            var overall = MetaMath.Smoothed(s[0] + s[2] + s[4], games, 10, 20);
            double C(int b) => Math.Clamp(1 + 2 * (MetaMath.Smoothed(s[b * 2], s[b * 2 + 1], 10, 20) - overall), 0.75, 1.25);
            result[hero] = (C(0), C(1), C(2));
        }
        return result;
    }

    public static int MatchCount(IReadOnlyList<ProPlayerRow> rows) => rows.Select(r => r.MatchId).Distinct().Count();
}

/// <summary>Valores padrão quando não há dados suficientes (seções 3.4 e 7.2).</summary>
public static class RoleFallbacks
{
    private static readonly Dictionary<string, (double E, double M, double L)> CurveByRole = new()
    {
        ["Carry"] = (0.85, 1.0, 1.2),
        ["Pusher"] = (1.15, 1.05, 0.85),
        ["Nuker"] = (1.1, 1.05, 0.9),
        ["Support"] = (1.05, 1.0, 0.95),
    };

    /// <summary>Média das curvas dos roles que o herói tem; 1/1/1 se nenhum.</summary>
    public static (double Early, double Mid, double Late) Curve(IReadOnlyList<string> roles)
    {
        var matches = roles.Where(CurveByRole.ContainsKey).Select(r => CurveByRole[r]).ToList();
        if (matches.Count == 0) return (1, 1, 1);
        return (matches.Average(m => m.E), matches.Average(m => m.M), matches.Average(m => m.L));
    }

    /// <summary>Distribuição de posições por role, para heróis sem amostra pro.</summary>
    public static double[] Positions(IReadOnlyList<string> roles)
    {
        var w = new double[5];
        if (roles.Contains("Carry")) { w[0] += 2; w[1] += 1; }
        if (roles.Contains("Nuker") || roles.Contains("Escape")) w[1] += 1;
        if (roles.Contains("Initiator") || roles.Contains("Durable")) w[2] += 2;
        if (roles.Contains("Support")) { w[3] += 2; w[4] += 2; }
        if (roles.Contains("Disabler")) { w[3] += 0.5; w[4] += 0.5; }
        var total = w.Sum();
        return total == 0 ? [0.2, 0.2, 0.2, 0.2, 0.2] : w.Select(x => x / total).ToArray();
    }
}
