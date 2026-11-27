using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Draft;
using DotaManager.Simulation.Match;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>
/// Joga uma série (seção 6.1): first pick sorteado no jogo 1 e do perdedor nos seguintes; lados cosméticos.
/// Depois de cada jogo: fadiga, domínio do herói jogado, forma e familiaridade com o meta.
/// </summary>
public static class SeriesPlayer
{
    public static IReadOnlyList<MatchResult> Play(CareerContext ctx, CareerState c, Fixture f, IRandomSource rng,
        bool narrate, WeekState week)
    {
        var scoutedBy = week.Scouted;
        var teamA = c.Teams[f.TeamA];
        var teamB = c.Teams[f.TeamB];
        var needed = f.BestOf / 2 + 1;
        var results = new List<MatchResult>();
        var firstPick = rng.Next(0, 2); // 0 = time A
        var game = 0;

        while (f.WinsA < needed && f.WinsB < needed)
        {
            game++;
            var lineupA = Lineup(c, teamA);
            var lineupB = Lineup(c, teamB);
            var aRadiant = rng.NextDouble() < 0.5;
            var mtA = ToMatchTeam(teamA, lineupA);
            var mtB = ToMatchTeam(teamB, lineupB);
            var radiant = aRadiant ? mtA : mtB;
            var dire = aRadiant ? mtB : mtA;
            var radiantTeam = aRadiant ? teamA : teamB;
            var direTeam = aRadiant ? teamB : teamA;

            // first pick em termos de lado do draft (0 = Radiant)
            var fpSide = (firstPick == 0) == aRadiant ? 0 : 1;
            var draft = new DraftEngine(ctx.Meta, ctx.Balance.Draft, ctx.DraftOrder,
                ToDraftTeam(radiantTeam, radiant, scoutedBy.Contains(radiantTeam.Id)),
                ToDraftTeam(direTeam, dire, scoutedBy.Contains(direTeam.Id)), fpSide).RunToEnd(rng);

            var decisive = (f.BestOf == 3 && game == 3) || (f.BestOf == 5 && game >= 4);
            var result = MatchEngine.Simulate(new MatchSetup
            {
                Radiant = radiant, Dire = dire, Draft = draft, Seed = rng.Next(0, int.MaxValue), Decisive = decisive, Narrate = narrate,
            }, ctx.Meta, ctx.Balance.Match);
            results.Add(result);

            var winnerIsA = (result.Winner == 0) == aRadiant;
            if (winnerIsA) f.WinsA++; else f.WinsB++;
            firstPick = winnerIsA ? 1 : 0; // perdedor escolhe primeiro no próximo jogo
            var killsA = aRadiant ? result.Kills[0] : result.Kills[1];
            var killsB = aRadiant ? result.Kills[1] : result.Kills[0];
            f.Games.Add(new GameSummary(winnerIsA ? f.TeamA : f.TeamB, result.DurationMin, killsA, killsB, result.KeyFactor.Sentence, result.Seed));

            AfterGame(ctx, c, result, [radiant, dire], [radiantTeam, direTeam], draft, week);
        }
        return results;
    }

    /// <summary>Titulares disponíveis; posição vazia é coberta pelo melhor reserva disponível.</summary>
    public static Player[] Lineup(CareerState c, Team t)
    {
        var lineup = new Player[5];
        var used = new HashSet<int>();
        for (var pos = 0; pos < 5; pos++)
        {
            var id = t.Starters[pos];
            if (id >= 0 && c.Players.ContainsKey(id) && !c.Unavailable.ContainsKey(id) && t.Roster.Contains(id))
            {
                lineup[pos] = c.Players[id];
                used.Add(id);
            }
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

    private static MatchTeam ToMatchTeam(Team t, Player[] lineup)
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
        Guidelines = new Simulation.Draft.DraftGuidelines
        {
            Level = t.Guidelines.Level, PriorityBans = t.Guidelines.PriorityBans, Style = t.Guidelines.Style,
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
                week.PlayedHeroes.Add((p.Id, heroId));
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

/// <summary>Estado de uma semana em resolução: o que foi jogado, treinado e observado.</summary>
public sealed class WeekState
{
    /// <summary>(jogador, herói) jogados na semana: não sofrem a queda semanal de domínio.</summary>
    public HashSet<(int Player, int Hero)> PlayedHeroes { get; } = [];
    /// <summary>(jogador, herói) treinados na semana.</summary>
    public HashSet<(int Player, int Hero)> TrainedHeroes { get; } = [];
    /// <summary>Jogadores que entraram em pelo menos um jogo.</summary>
    public HashSet<int> Played { get; } = [];
    /// <summary>Times que gastaram 1 slot em scouting do adversário (seção 2, item 4).</summary>
    public HashSet<int> Scouted { get; } = [];
    /// <summary>Resultado de série por time nesta semana (+1 vitória, −1 derrota).</summary>
    public Dictionary<int, List<int>> SeriesResults { get; } = [];
    public List<Fixture> PlayedFixtures { get; } = [];
    /// <summary>Partidas narradas do time humano (relatório pós-jogo).</summary>
    public List<MatchResult> HumanMatches { get; } = [];
}
