using DotaManager.Domain.Career;
using DotaManager.Domain.Draft;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Draft;
using DotaManager.Simulation.Match;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>Tudo que define um jogo da série antes do draft.</summary>
public sealed record GameSetup(
    Fixture Fixture, int GameNumber, Team Radiant, Team Dire, Player[] RadiantLineup, Player[] DireLineup,
    int FirstPickSide, int Seed)
{
    public MatchTeam RadiantTeam => SeriesPlayer.ToMatchTeam(Radiant, RadiantLineup);
    public MatchTeam DireTeam => SeriesPlayer.ToMatchTeam(Dire, DireLineup);
}

/// <summary>
/// Joga séries (seção 6.1): first pick sorteado no jogo 1 e do perdedor nos seguintes; lados cosméticos.
/// Cada jogo tem seed próprio (carreira, série, jogo), então pausar no draft ao vivo e retomar depois dá o mesmo jogo.
/// </summary>
public static class SeriesPlayer
{
    public static void Play(CareerContext ctx, CareerState c, Fixture f, WeekState week, bool narrate)
    {
        while (!f.Played)
        {
            var setup = Prepare(c, f);
            var draft = CreateDraft(ctx, c, setup, week).RunToEnd(new SeededRandom(setup.Seed ^ 0x2545F491));
            Finish(ctx, c, setup, draft, week, narrate);
        }
    }

    public static int GameSeed(CareerState c, Fixture f, int game) => unchecked(c.Seed * 486_187_739 + f.Id * 7919 + game * 104_729);

    public static GameSetup Prepare(CareerState c, Fixture f)
    {
        var game = f.Games.Count + 1;
        var seed = GameSeed(c, f, game);
        var rng = new SeededRandom(seed);
        var teamA = c.Teams[f.TeamA];
        var teamB = c.Teams[f.TeamB];
        // First pick: sorteio no jogo 1; depois, de quem perdeu o jogo anterior.
        var fpTeam = game == 1 ? (rng.Next(0, 2) == 0 ? f.TeamA : f.TeamB)
            : f.Games[^1].Winner == f.TeamA ? f.TeamB : f.TeamA;
        var aRadiant = rng.NextDouble() < 0.5;
        var radiant = aRadiant ? teamA : teamB;
        var dire = aRadiant ? teamB : teamA;
        return new GameSetup(f, game, radiant, dire, Lineup(c, radiant), Lineup(c, dire), fpTeam == radiant.Id ? 0 : 1, seed);
    }

    /// <summary>Recria o jogo pausado no draft ao vivo a partir do que foi salvo.</summary>
    public static GameSetup FromLive(CareerState c, LiveGame live)
    {
        var f = c.Fixtures.First(x => x.Id == live.FixtureId);
        return new GameSetup(f, live.GameNumber, c.Teams[live.RadiantTeamId], c.Teams[live.DireTeamId],
            live.RadiantLineup.Select(id => c.Players[id]).ToArray(), live.DireLineup.Select(id => c.Players[id]).ToArray(),
            live.FirstPickSide, live.Seed);
    }

    public static DraftEngine CreateDraft(CareerContext ctx, CareerState c, GameSetup s, WeekState week) =>
        new(ctx.Meta, ctx.Balance.Draft, ctx.DraftOrder,
            ToDraftTeam(s.Radiant, s.RadiantTeam, week.Scouted.Contains(s.Radiant.Id)),
            ToDraftTeam(s.Dire, s.DireTeam, week.Scouted.Contains(s.Dire.Id)), s.FirstPickSide);

    /// <summary>Simula o jogo com o draft pronto e registra tudo: placar da série, fadiga, domínio, forma, relatório.</summary>
    /// <summary>Monta a partida (mesmo seed, mesmos times): a prévia ao vivo e o resultado final são o mesmo jogo.</summary>
    public static MatchSetup MatchSetupFor(GameSetup s, DraftResult draft, bool narrate, IReadOnlyList<StanceOrder>? orders = null)
    {
        var f = s.Fixture;
        var decisive = (f.BestOf == 3 && s.GameNumber == 3) || (f.BestOf == 5 && s.GameNumber >= 4);
        return new MatchSetup
        {
            Radiant = s.RadiantTeam, Dire = s.DireTeam, Draft = draft, Seed = s.Seed + 1, Decisive = decisive, Narrate = narrate,
            Orders = orders ?? [],
        };
    }

    public static MatchResult Finish(CareerContext ctx, CareerState c, GameSetup s, DraftResult draft, WeekState week, bool narrate,
        IReadOnlyList<StanceOrder>? orders = null)
    {
        var f = s.Fixture;
        var setup = MatchSetupFor(s, draft, narrate, orders);
        var radiant = setup.Radiant;
        var dire = setup.Dire;
        var result = MatchEngine.Simulate(setup, ctx.Meta, ctx.Balance.Match);

        var winnerTeam = result.Winner == 0 ? s.Radiant.Id : s.Dire.Id;
        if (winnerTeam == f.TeamA) f.WinsA++; else f.WinsB++;
        var radiantIsA = s.Radiant.Id == f.TeamA;
        var killsA = radiantIsA ? result.Kills[0] : result.Kills[1];
        var killsB = radiantIsA ? result.Kills[1] : result.Kills[0];
        int[] Ids(IEnumerable<int> heroes) => heroes.Select(h => ctx.Meta.HeroIds[h]).ToArray();
        var (sideA, sideB) = radiantIsA ? (0, 1) : (1, 0);
        f.Games.Add(new GameSummary(winnerTeam, result.DurationMin, killsA, killsB, result.KeyFactor.Sentence, s.Seed,
            Ids(draft.Picks[sideA]), Ids(draft.Picks[sideB]), Ids(draft.Bans[sideA]), Ids(draft.Bans[sideB])));

        AfterGame(ctx, c, result, [radiant, dire], [s.Radiant, s.Dire], draft, week);
        if (f.TeamA == c.HumanTeamId || f.TeamB == c.HumanTeamId)
        {
            var report = BuildReport(ctx, c, s, result, draft);
            c.MatchReports.Add(report);
            week.HumanReports.Add(report.Id);
        }
        return result;
    }

    public static int ReportId(Fixture f, int game) => f.Id * 10 + game;

    private static MatchReport BuildReport(CareerContext ctx, CareerState c, GameSetup s, MatchResult r, DraftResult d)
    {
        int[] Line(int side, Func<PlayerLine, int> sel) =>
            Enumerable.Range(0, 5).Select(slot => sel(r.Players.First(p => p.Side == side && p.Slot == slot))).ToArray();
        return new MatchReport
        {
            Id = ReportId(s.Fixture, s.GameNumber),
            FixtureId = s.Fixture.Id,
            GameNumber = s.GameNumber,
            Season = c.Season,
            Week = c.Week,
            Stage = s.Fixture.Stage,
            RadiantTeamId = s.Radiant.Id,
            DireTeamId = s.Dire.Id,
            WinnerTeamId = r.Winner == 0 ? s.Radiant.Id : s.Dire.Id,
            DurationMin = r.DurationMin,
            Kills = [.. r.Kills],
            PicksHeroIds = [d.Picks[0].Select(h => ctx.Meta.HeroIds[h]).ToArray(), d.Picks[1].Select(h => ctx.Meta.HeroIds[h]).ToArray()],
            BansHeroIds = [d.Bans[0].Select(h => ctx.Meta.HeroIds[h]).ToArray(), d.Bans[1].Select(h => ctx.Meta.HeroIds[h]).ToArray()],
            PlayerNicks = [s.RadiantLineup.Select(p => p.Nick).ToArray(), s.DireLineup.Select(p => p.Nick).ToArray()],
            PlayerKills = [Line(0, p => p.Kills), Line(1, p => p.Kills)],
            PlayerDeaths = [Line(0, p => p.Deaths), Line(1, p => p.Deaths)],
            DraftScore = [Math.Round(d.Score[0], 1), Math.Round(d.Score[1], 1)],
            FirstPickSide = d.FirstPickSide,
            KeyFactor = r.KeyFactor.Sentence,
            Factors = r.Factors.RadiantImpact.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            Events = r.Events.Select(e => new ReportEvent(e.Minute, e.Clock, e.Kind.ToString(), e.Side, e.Text, e.Score[0], e.Score[1], Math.Round(e.NetWorthDiff))).ToList(),
            DraftLog = d.Log.Select(a => new DraftLogEntry(a.Side, a.IsPick, ctx.Meta.HeroIds[a.HeroIndex], a.IsPick ? a.Slot : -1)).ToList(),
        };
    }

    /// <summary>Titulares disponíveis; posição vazia é coberta pelo melhor reserva disponível.</summary>
    public static Player[] Lineup(CareerState c, Team t)
    {
        var lineup = new Player[5];
        var used = new HashSet<int>();
        for (var pos = 0; pos < 5; pos++)
        {
            var id = t.Starters[pos];
            if (id >= 0 && c.Players.ContainsKey(id) && !c.Unavailable.ContainsKey(id) && t.Roster.Contains(id) && used.Add(id))
                lineup[pos] = c.Players[id];
        }
        for (var pos = 0; pos < 5; pos++)
        {
            if (lineup[pos] is not null) continue;
            var sub = t.Roster.Where(id => !used.Contains(id) && !c.Unavailable.ContainsKey(id) && c.Players.ContainsKey(id))
                .Select(id => c.Players[id])
                .OrderByDescending(p => p.Position == pos + 1 ? 1 : 0).ThenByDescending(p => p.Attributes.Average([.. PlayerAttributes.All]))
                .FirstOrDefault()
                ?? t.Roster.Where(id => !used.Contains(id) && c.Players.ContainsKey(id)).Select(id => c.Players[id]).First();
            lineup[pos] = sub;
            used.Add(sub.Id);
        }
        return lineup;
    }

    public static MatchTeam ToMatchTeam(Team t, Player[] lineup)
    {
        var captainSlot = Array.FindIndex(lineup, p => p.Id == t.CaptainId);
        return new MatchTeam
        {
            Name = t.Name, Tag = t.Tag, Lineup = lineup, CaptainSlot = captainSlot >= 0 ? captainSlot : 4,
            Teamplay = t.Teamplay, MetaFamiliarity = t.MetaFamiliarity, Style = t.Style,
        };
    }

    private static DraftTeam ToDraftTeam(Team t, MatchTeam mt, bool scouted) => new()
    {
        Name = t.Name,
        Lineup = mt.Lineup,
        CaptainSlot = mt.CaptainSlot,
        MetaFamiliarity = t.MetaFamiliarity,
        HasScouting = scouted,
        // No draft ao vivo o manager decide; as diretrizes só valem para a IA do capitão.
        Guidelines = new Simulation.Draft.DraftGuidelines
        {
            Level = t.Guidelines.Level == DraftInterference.AoVivo ? DraftInterference.Livre : t.Guidelines.Level,
            PriorityBans = t.Guidelines.PriorityBans, Style = t.Guidelines.Style,
        },
    };

    private static void AfterGame(CareerContext ctx, CareerState c, MatchResult r, MatchTeam[] sides, Team[] teams,
        DraftResult draft, WeekState week)
    {
        var wb = ctx.Config.Wellbeing;
        var tr = ctx.Config.Training;
        for (var side = 0; side < 2; side++)
        {
            for (var slot = 0; slot < 5; slot++)
            {
                var p = sides[side].Lineup[slot];
                p.Fatigue = Math.Clamp(p.Fatigue + wb.FatiguePerGame, 0, 100);
                var heroId = ctx.Meta.HeroIds[draft.Picks[side][slot]];
                var hero = p.HeroPool.Find(h => h.HeroId == heroId);
                if (hero is not null) hero.Mastery = Math.Min(100, hero.Mastery + tr.MasteryPerGamePlayed);
                week.PlayedHeroes.Add(WeekState.Key(p.Id, heroId));
                week.Played.Add(p.Id);

                // Forma: vitória/derrota mais o saldo de kills, na escala −5 a +5 (seção 4.1).
                var line = r.Players.First(x => x.Side == side && x.Slot == slot);
                var perf = Math.Clamp((r.Winner == side ? 1.5 : -1.5) + (line.Kills - line.Deaths) / 3.0, -5, 5);
                if (!c.RecentPerformance.TryGetValue(p.Id, out var list)) c.RecentPerformance[p.Id] = list = [];
                list.Add(perf);
                if (list.Count > wb.FormWindow) list.RemoveAt(0);
                p.Form = Math.Round(list.Average(), 2);
            }
        }
        foreach (var team in teams)
            team.MetaFamiliarity = Math.Min(100, team.MetaFamiliarity + tr.FamiliarityPerGame);
    }
}
