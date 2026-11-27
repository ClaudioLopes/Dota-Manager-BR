using DotaManager.Domain.Career;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>
/// Calendário competitivo (seção 2): liga regional em turno e returno, playoffs top 4, qualificatório em dupla
/// eliminação, TI com fase suíça e playoffs em dupla eliminação. As fases seguintes são criadas à medida que
/// as anteriores terminam (<see cref="Progress"/>), inclusive dentro da mesma semana.
/// </summary>
public static class Competition
{
    // ---------- Liga ----------

    /// <summary>
    /// Cria as 14 rodadas da liga de cada região (método do círculo; returno espelhado) e, onde houver, as da
    /// segunda divisão, nas mesmas semanas.
    /// </summary>
    public static void ScheduleSeason(CareerContext ctx, CareerState c)
    {
        var cal = ctx.Config.Calendar;
        foreach (var region in c.Regions)
            for (var division = 1; division <= SecondDivision.Division; division++)
            {
                var teams = c.TeamsIn(region.Code, division).Select(t => t.Id).OrderBy(id => id).ToList();
                if (teams.Count < 2) continue;
                var (type, prefix) = division == 1 ? (TournamentType.Liga, "Liga") : (TournamentType.SegundaDivisao, "D2");
                var rounds = RoundRobin(teams);
                for (var r = 0; r < rounds.Count && r < cal.LeagueFirstHalf.Length; r++)
                {
                    foreach (var (a, b) in rounds[r])
                    {
                        Add(c, cal.LeagueFirstHalf[r], type, region.Code, $"{prefix} R{r + 1}", a, b, cal.LeagueBestOf);
                        Add(c, cal.LeagueSecondHalf[r], type, region.Code, $"{prefix} R{r + 8}", b, a, cal.LeagueBestOf);
                    }
                }
            }
    }

    public static List<List<(int A, int B)>> RoundRobin(IReadOnlyList<int> teams)
    {
        var list = teams.ToList();
        if (list.Count % 2 == 1) list.Add(-1);
        var n = list.Count;
        var rounds = new List<List<(int, int)>>();
        for (var r = 0; r < n - 1; r++)
        {
            var round = new List<(int, int)>();
            for (var i = 0; i < n / 2; i++)
            {
                var a = list[i];
                var b = list[n - 1 - i];
                if (a >= 0 && b >= 0) round.Add(r % 2 == 0 ? (a, b) : (b, a));
            }
            rounds.Add(round);
            // Gira todos menos o primeiro.
            var last = list[^1];
            list.RemoveAt(n - 1);
            list.Insert(1, last);
        }
        return rounds;
    }

    /// <summary>Tabela da liga da região: divisão 1 (liga regional) ou 2 (segunda divisão).</summary>
    public static IReadOnlyList<StandingRow> Standings(CareerState c, string region, int division = 1)
    {
        var type = division == 1 ? TournamentType.Liga : TournamentType.SegundaDivisao;
        var rows = c.TeamsIn(region, division).ToDictionary(t => t.Id, t => new int[4]);
        foreach (var f in c.Fixtures.Where(f => f.Season == c.Season && f.Tournament == type && f.Region == region && f.Played))
        {
            if (!rows.ContainsKey(f.TeamA) || !rows.ContainsKey(f.TeamB)) continue;
            rows[f.Winner][0]++;
            rows[f.Loser][1]++;
            rows[f.TeamA][2] += f.WinsA; rows[f.TeamA][3] += f.WinsB;
            rows[f.TeamB][2] += f.WinsB; rows[f.TeamB][3] += f.WinsA;
        }
        return rows.Select(kv => new StandingRow(kv.Key, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3]))
            .OrderByDescending(r => r.SeriesWins).ThenByDescending(r => r.GameDiff).ThenByDescending(r => c.CircuitPoints.GetValueOrDefault(r.TeamId))
            .ThenBy(r => r.TeamId).ToList();
    }

    // ---------- Fases criadas ao longo da temporada ----------

    /// <summary>Cria as fases que começam nesta semana (playoffs, qualificatório, TI).</summary>
    public static void PrepareWeek(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        var cal = ctx.Config.Calendar;
        if (c.Week == cal.PlayoffSemisWeek)
            foreach (var region in c.Regions)
            {
                var top = Standings(c, region.Code).Take(4).Select(r => r.TeamId).ToList();
                Add(c, c.Week, TournamentType.Playoff, region.Code, "PO-SF1", top[0], top[3], 3);
                Add(c, c.Week, TournamentType.Playoff, region.Code, "PO-SF2", top[1], top[2], 3);
            }

        if (c.Week == cal.QualifierWeeks[0]) StartQualifier(c);
        if (c.Week == cal.TiSwissWeeks[0]) SwissRound(c, rng, 1);
    }

    /// <summary>
    /// Gera a próxima rodada de cada fase cuja rodada anterior terminou. Retorna true se criou algo novo nesta semana
    /// (o motor joga de novo até não haver nada).
    /// </summary>
    public static bool Progress(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        var cal = ctx.Config.Calendar;
        var before = c.Fixtures.Count;
        var season = c.Fixtures.Where(f => f.Season == c.Season).ToList();
        Fixture? Get(string stage, string? region = null) => season.Find(f => f.Stage == stage && f.Region == region);
        bool Done(params Fixture?[] fs) => fs.All(f => f is { Played: true });

        foreach (var region in c.Regions.Select(r => r.Code))
        {
            // Playoffs regionais: final BO5 na semana seguinte às semifinais.
            var sf1 = Get("PO-SF1", region);
            var sf2 = Get("PO-SF2", region);
            if (c.Week == cal.PlayoffFinalWeek && Done(sf1, sf2) && Get("PO-F", region) is null)
                Add(c, c.Week, TournamentType.Playoff, region, "PO-F", sf1!.Winner, sf2!.Winner, cal.PlayoffFinalBestOf);

            // Qualificatório: dupla eliminação com 4 times.
            var wb1 = Get("Q-WB1", region);
            var wb2 = Get("Q-WB2", region);
            if (Done(wb1, wb2) && Get("Q-WBF", region) is null)
            {
                Add(c, c.Week, TournamentType.Qualificatorio, region, "Q-WBF", wb1!.Winner, wb2!.Winner, 3);
                Add(c, c.Week, TournamentType.Qualificatorio, region, "Q-LB1", wb1.Loser, wb2.Loser, 3);
            }
            var wbf = Get("Q-WBF", region);
            var lb1 = Get("Q-LB1", region);
            if (c.Week == cal.QualifierWeeks[1] && Done(wbf, lb1) && Get("Q-LBF", region) is null)
                Add(c, c.Week, TournamentType.Qualificatorio, region, "Q-LBF", wbf!.Loser, lb1!.Winner, 3);
            var lbf = Get("Q-LBF", region);
            if (Done(wbf, lbf) && Get("Q-GF", region) is null)
                Add(c, c.Week, TournamentType.Qualificatorio, region, "Q-GF", wbf!.Winner, lbf!.Winner, 3);
        }

        // TI: suíça (3 rodadas na 1ª semana, 2 na 2ª) e playoffs.
        for (var round = 1; round < 5; round++)
        {
            var current = season.Where(f => f.Stage == $"TI-Swiss{round}").ToList();
            var next = season.Any(f => f.Stage == $"TI-Swiss{round + 1}");
            var weekForNext = round + 1 <= 3 ? cal.TiSwissWeeks[0] : cal.TiSwissWeeks[1];
            if (current.Count > 0 && current.All(f => f.Played) && !next && c.Week == weekForNext)
                SwissRound(c, rng, round + 1);
        }
        var swissDone = season.Any(f => f.Stage == "TI-Swiss5") && season.Where(f => f.Stage.StartsWith("TI-Swiss")).All(f => f.Played);
        if (swissDone && c.Week == cal.TiPlayoffWeeks[0] && !season.Any(f => f.Stage.StartsWith("TI-WBQF")))
        {
            var seeds = SwissRecords(c).Where(r => r.Value.Wins == 3).OrderByDescending(r => r.Value.Wins - r.Value.Losses)
                .ThenByDescending(r => c.CircuitPoints.GetValueOrDefault(r.Key)).Select(r => r.Key).ToList();
            for (var i = 0; i < 4; i++) Add(c, c.Week, TournamentType.TheInternational, null, $"TI-WBQF{i + 1}", seeds[i], seeds[7 - i], 3);
        }
        Fixture? Ti(string s) => season.Find(f => f.Stage == s);
        var qf = Enumerable.Range(1, 4).Select(i => Ti($"TI-WBQF{i}")).ToArray();
        if (Done(qf) && qf.Length == 4 && Ti("TI-WBSF1") is null)
        {
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-WBSF1", qf[0]!.Winner, qf[3]!.Winner, 3);
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-WBSF2", qf[1]!.Winner, qf[2]!.Winner, 3);
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-LB1a", qf[0]!.Loser, qf[3]!.Loser, 3);
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-LB1b", qf[1]!.Loser, qf[2]!.Loser, 3);
        }
        Fixture?[] sf = [Ti("TI-WBSF1"), Ti("TI-WBSF2")];
        Fixture?[] lbr1 = [Ti("TI-LB1a"), Ti("TI-LB1b")];
        if (Done(sf) && Done(lbr1) && Ti("TI-LB2a") is null)
        {
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-LB2a", sf[0]!.Loser, lbr1[1]!.Winner, 3);
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-LB2b", sf[1]!.Loser, lbr1[0]!.Winner, 3);
        }
        Fixture?[] lbr2 = [Ti("TI-LB2a"), Ti("TI-LB2b")];
        if (c.Week == cal.TiPlayoffWeeks[1] && Done(sf) && Done(lbr2) && Ti("TI-WBF") is null)
        {
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-WBF", sf[0]!.Winner, sf[1]!.Winner, 3);
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-LB3", lbr2[0]!.Winner, lbr2[1]!.Winner, 3);
        }
        if (Done(Ti("TI-WBF"), Ti("TI-LB3")) && Ti("TI-LBF") is null)
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-LBF", Ti("TI-WBF")!.Loser, Ti("TI-LB3")!.Winner, 3);
        if (Done(Ti("TI-WBF"), Ti("TI-LBF")) && Ti("TI-GF") is null)
            Add(c, c.Week, TournamentType.TheInternational, null, "TI-GF", Ti("TI-WBF")!.Winner, Ti("TI-LBF")!.Winner, cal.TiFinalBestOf);

        return c.Fixtures.Count > before;
    }

    // ---------- Qualificatório e vagas do TI ----------

    /// <summary>
    /// Vagas (seção 2): 6 campeões regionais + 4 convites por pontos de circuito entre os não classificados;
    /// os 4 melhores da liga ainda sem vaga em cada região disputam a última vaga da região.
    /// </summary>
    public static void StartQualifier(CareerState c)
    {
        c.TiTeams.Clear();
        foreach (var region in c.Regions)
        {
            var final = c.Fixtures.Find(f => f.Season == c.Season && f.Stage == "PO-F" && f.Region == region.Code);
            if (final is { Played: true }) c.TiTeams.Add(final.Winner);
        }
        var invites = c.CircuitPoints.Where(kv => !c.TiTeams.Contains(kv.Key) && c.Teams.ContainsKey(kv.Key))
            .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(4).Select(kv => kv.Key).ToList();
        c.TiTeams.AddRange(invites);

        foreach (var region in c.Regions)
        {
            var q = Standings(c, region.Code).Select(r => r.TeamId).Where(id => !c.TiTeams.Contains(id)).Take(4).ToList();
            if (q.Count < 4) continue;
            Add(c, c.Week, TournamentType.Qualificatorio, region.Code, "Q-WB1", q[0], q[3], 3);
            Add(c, c.Week, TournamentType.Qualificatorio, region.Code, "Q-WB2", q[1], q[2], 3);
        }
    }

    /// <summary>Fecha o qualificatório: o vencedor da grande final de cada região entra no TI.</summary>
    public static void FinishQualifier(CareerState c)
    {
        foreach (var region in c.Regions)
        {
            var gf = c.Fixtures.Find(f => f.Season == c.Season && f.Stage == "Q-GF" && f.Region == region.Code);
            if (gf is { Played: true } && !c.TiTeams.Contains(gf.Winner)) c.TiTeams.Add(gf.Winner);
        }
    }

    // ---------- Fase suíça do TI ----------

    public static Dictionary<int, (int Wins, int Losses)> SwissRecords(CareerState c)
    {
        var rec = c.TiTeams.ToDictionary(t => t, _ => (Wins: 0, Losses: 0));
        foreach (var f in c.Fixtures.Where(f => f.Season == c.Season && f.Stage.StartsWith("TI-Swiss") && f.Played))
        {
            if (rec.TryGetValue(f.Winner, out var w)) rec[f.Winner] = (w.Wins + 1, w.Losses);
            if (rec.TryGetValue(f.Loser, out var l)) rec[f.Loser] = (l.Wins, l.Losses + 1);
        }
        return rec;
    }

    /// <summary>Emparelha times com o mesmo placar, evitando revanche; 3 vitórias classificam, 3 derrotas eliminam.</summary>
    public static void SwissRound(CareerState c, IRandomSource rng, int round)
    {
        var records = SwissRecords(c);
        var played = c.Fixtures.Where(f => f.Season == c.Season && f.Stage.StartsWith("TI-Swiss"))
            .Select(f => (Math.Min(f.TeamA, f.TeamB), Math.Max(f.TeamA, f.TeamB))).ToHashSet();
        var active = records.Where(r => r.Value.Wins < 3 && r.Value.Losses < 3).ToList();
        foreach (var group in active.GroupBy(r => r.Value).OrderByDescending(g => g.Key.Wins - g.Key.Losses))
        {
            var teams = group.Select(g => g.Key).OrderBy(_ => rng.NextDouble()).ToList();
            while (teams.Count >= 2)
            {
                var a = teams[0];
                var partner = teams.Skip(1).FirstOrDefault(b => !played.Contains((Math.Min(a, b), Math.Max(a, b))), teams[1]);
                Add(c, c.Week, TournamentType.TheInternational, null, $"TI-Swiss{round}", a, partner, 3);
                teams.Remove(a);
                teams.Remove(partner);
            }
        }
    }

    /// <summary>Colocação final no TI (1º a 16º) quando a grande final termina.</summary>
    public static Dictionary<int, int> TiPlacements(CareerState c)
    {
        var season = c.Fixtures.Where(f => f.Season == c.Season).ToList();
        Fixture? Ti(string s) => season.Find(f => f.Stage == s);
        var result = new Dictionary<int, int>();
        var gf = Ti("TI-GF");
        if (gf is not { Played: true }) return result;
        result[gf.Winner] = 1;
        result[gf.Loser] = 2;
        result[Ti("TI-LBF")!.Loser] = 3;
        result[Ti("TI-LB3")!.Loser] = 4;
        result[Ti("TI-LB2a")!.Loser] = 5;
        result[Ti("TI-LB2b")!.Loser] = 5;
        result[Ti("TI-LB1a")!.Loser] = 7;
        result[Ti("TI-LB1b")!.Loser] = 7;
        var eliminated = SwissRecords(c).Where(r => r.Value.Wins < 3)
            .OrderByDescending(r => r.Value.Wins).ThenByDescending(r => c.CircuitPoints.GetValueOrDefault(r.Key)).ToList();
        for (var i = 0; i < eliminated.Count; i++) result[eliminated[i].Key] = 9 + i;
        return result;
    }

    // ---------- Auxiliares ----------

    public static Fixture Add(CareerState c, int week, TournamentType type, string? region, string stage, int a, int b, int bestOf)
    {
        var f = new Fixture
        {
            Id = c.NextFixtureId++, Season = c.Season, Week = week, Tournament = type, Region = region,
            Stage = stage, TeamA = a, TeamB = b, BestOf = bestOf,
        };
        c.Fixtures.Add(f);
        return f;
    }

    public static string WeekPhase(CareerContext ctx, int week)
    {
        var cal = ctx.Config.Calendar;
        if (week < cal.LeagueFirstHalf[0]) return "Pré-temporada";
        if (cal.LeagueFirstHalf.Contains(week)) return "Liga regional (turno)";
        if (cal.LeagueSecondHalf.Contains(week)) return "Liga regional (returno)";
        if (week < cal.LeagueSecondHalf[0]) return "Janela de meio de temporada";
        if (week == cal.PlayoffSemisWeek || week == cal.PlayoffFinalWeek) return "Playoffs regionais";
        if (cal.QualifierWeeks.Contains(week)) return "Qualificatório do TI";
        if (cal.TiSwissWeeks.Contains(week) || cal.TiPlayoffWeeks.Contains(week)) return "The International";
        return "Off-season";
    }
}
