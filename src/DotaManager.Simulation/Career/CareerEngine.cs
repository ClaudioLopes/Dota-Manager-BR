using DotaManager.Domain.Career;
using DotaManager.Simulation.Match;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

public sealed record AdvanceOptions
{
    /// <summary>O time humano decide como a IA (runner de calibração da carreira).</summary>
    public bool Autopilot { get; init; }
    /// <summary>No piloto automático, um manager demitido é recontratado para a simulação continuar.</summary>
    public bool RehireWhenFired { get; init; } = true;
    /// <summary>Narra as partidas do time humano (relatório pós-jogo).</summary>
    public bool NarrateHuman { get; init; } = true;
}

public sealed record WeekReport(
    int Season, int Week, string Phase, IReadOnlyList<Fixture> Fixtures, IReadOnlyList<MatchResult> HumanMatches, int NewMessages);

/// <summary>
/// Resolve uma semana na ordem da seção 2: decisões (IA), treino, partidas, depois finanças e moral.
/// Tudo que o jogador decide acontece antes; durante a resolução não há input.
/// </summary>
public static class CareerEngine
{
    public static WeekReport AdvanceWeek(CareerContext ctx, CareerState c, AdvanceOptions? options = null)
    {
        options ??= new AdvanceOptions();
        var cfg = ctx.Config;
        var cal = cfg.Calendar;
        // HashCode.Combine muda a cada processo: o seed da semana tem de ser fixo para a carreira ser reproduzível.
        var rng = new SeededRandom(unchecked(c.Seed * 1_000_003 + c.Season * 1_009 + c.Week * 31));
        var week = new WeekState();
        var inboxBefore = c.Inbox.Count;
        var season = c.Season;
        var weekNumber = c.Week;
        var phase = Competition.WeekPhase(ctx, c.Week);

        if (c.Fired && options.Autopilot && options.RehireWhenFired)
        {
            c.Fired = false;
            c.BoardConfidence = 50;
            c.Message(InboxKind.Diretoria, "Novo manager contratado", "A simulação segue com um novo manager.");
        }

        // 1. Decisões dos times da IA (e do humano no piloto automático)
        var window = cal.TransferWindows.Contains(c.Week);
        var offSeason = c.Week >= cal.OffSeasonStart;
        foreach (var team in c.Teams.Values.OrderBy(t => t.Id).ToList())
        {
            if (!c.Teams.ContainsKey(team.Id)) continue;
            var ai = !team.IsHuman || options.Autopilot;
            if (ai)
            {
                var reshuffle = offSeason
                    ? team.LastSeasonTiPlacement is 0 or > 8 ? cfg.Ai.ReshuffleBadSeasonChance : cfg.Ai.ReshuffleBaseChance
                    : 0;
                AiManager.Market(ctx, c, team, rng, window, reshuffle);
                var avgFatigue = team.Roster.Where(c.Players.ContainsKey).Select(id => c.Players[id].Fatigue).DefaultIfEmpty(0).Average();
                team.Training = AiManager.PlanFor(team.IsHuman ? AiTrainingProfile.Equilibrado : team.AiProfile, avgFatigue);
            }
            AiManager.EnsurePlayable(ctx, c, team);
            if (ai) AiManager.SelectLineup(ctx, c, team);
        }

        // 2. Fases que começam nesta semana
        Competition.PrepareWeek(ctx, c, rng);
        Competition.Progress(ctx, c, rng);

        // 3. Treino
        foreach (var team in c.Teams.Values.OrderBy(t => t.Id)) WeeklyCare.Train(ctx, c, team, rng, week);

        // 4. Partidas (fases seguintes podem ser criadas na mesma semana)
        while (true)
        {
            var pending = c.Fixtures.Where(f => f.Season == c.Season && f.Week == c.Week && !f.Played).OrderBy(f => f.Id).ToList();
            if (pending.Count == 0)
            {
                if (!Competition.Progress(ctx, c, rng)) break;
                continue;
            }
            foreach (var f in pending)
            {
                var human = f.TeamA == c.HumanTeamId || f.TeamB == c.HumanTeamId;
                var results = SeriesPlayer.Play(ctx, c, f, rng, options.NarrateHuman && human, week);
                if (human) week.HumanMatches.AddRange(results);
                week.PlayedFixtures.Add(f);
                AfterSeries(ctx, c, f, week);
            }
        }

        // 5. Finanças e bem-estar
        WeeklyFinances(ctx, c, options);
        WeeklyCare.EndOfWeek(ctx, c, rng, week);

        // 6. Marcos do calendário
        if (c.Week == cal.PlayoffFinalWeek) CloseRegionalSeason(ctx, c);
        if (c.Week == cal.QualifierWeeks[^1]) CloseQualifier(ctx, c);
        if (c.Week == cal.TiPlayoffWeeks[^1]) CloseInternational(ctx, c);
        if (c.Week == cal.OffSeasonStart)
            foreach (var team in c.Teams.Values.Where(t => !t.IsHuman || options.Autopilot)) AiManager.Renewals(ctx, c, team, rng);

        if (c.Week >= cal.SeasonWeeks) OffSeason.Rollover(ctx, c, rng);
        else c.Week++;

        return new WeekReport(season, weekNumber, phase, week.PlayedFixtures, week.HumanMatches, c.Inbox.Count - inboxBefore);
    }

    private static void AfterSeries(CareerContext ctx, CareerState c, Fixture f, WeekState week)
    {
        var b = ctx.Config.Board;
        var e = ctx.Config.Economy;
        foreach (var (team, won) in new[] { (f.Winner, true), (f.Loser, false) })
        {
            if (!week.SeriesResults.TryGetValue(team, out var list)) week.SeriesResults[team] = list = [];
            list.Add(won ? 1 : -1);
            if (c.Teams.TryGetValue(team, out var t)) Board.AddPrestige(t, won ? b.PrestigeSeriesWin : b.PrestigeSeriesLoss);
        }
        // Pontos de circuito: vitória na liga; playoffs regionais valem em dobro (seção 2).
        var points = f.Tournament switch
        {
            TournamentType.Liga => e.CircuitPointsPerSeriesWin,
            TournamentType.Playoff => e.CircuitPointsPerSeriesWin * e.PlayoffCircuitMultiplier,
            _ => 0,
        };
        if (points > 0) c.CircuitPoints[f.Winner] = c.CircuitPoints.GetValueOrDefault(f.Winner) + points;

        if (f.TeamA == c.HumanTeamId || f.TeamB == c.HumanTeamId)
        {
            var human = c.HumanTeam;
            var opponent = c.Teams[f.TeamA == human.Id ? f.TeamB : f.TeamA];
            var (mine, theirs) = f.TeamA == human.Id ? (f.WinsA, f.WinsB) : (f.WinsB, f.WinsA);
            var won = f.Winner == human.Id;
            var factor = won ? "" : " " + f.Games.Last(g => g.Winner != human.Id).KeyFactor;
            c.Message(InboxKind.Resultado, $"{(won ? "Vitória" : "Derrota")} {mine}x{theirs} contra {opponent.Name} ({f.Stage})", factor.Trim());
        }
    }

    private static void WeeklyFinances(CareerContext ctx, CareerState c, AdvanceOptions options)
    {
        var b = ctx.Config.Board;
        foreach (var t in c.Teams.Values)
        {
            Economy.Post(c, t, "Patrocínio", t.WeeklySponsor);
            var salaries = t.Roster.Sum(id => c.Contracts.TryGetValue(id, out var k) ? k.WeeklySalary : 0);
            Economy.Post(c, t, "Salários", -salaries);
            if (t.Coach is not null) Economy.Post(c, t, "Coach", -t.Coach.WeeklySalary);

            t.WeeksNegativeCash = t.Cash < 0 ? t.WeeksNegativeCash + 1 : 0;
            if (t.IsHuman && t.WeeksNegativeCash >= b.NegativeCashWeeks)
            {
                Board.AdjustConfidence(c, b.NegativeCashPenalty, $"Caixa negativo por {b.NegativeCashWeeks} semanas seguidas.");
                t.WeeksNegativeCash = 0;
            }
        }
    }

    /// <summary>Semana 19: campeões regionais, prêmios da liga e prestígio.</summary>
    private static void CloseRegionalSeason(CareerContext ctx, CareerState c)
    {
        var e = ctx.Config.Economy;
        foreach (var region in c.Regions)
        {
            var season = c.Fixtures.Where(f => f.Season == c.Season && f.Region == region.Code).ToList();
            var final = season.Find(f => f.Stage == "PO-F");
            if (final is not { Played: true }) continue;
            var order = new List<int> { final.Winner, final.Loser };
            order.AddRange(season.Where(f => f.Stage.StartsWith("PO-SF")).Select(f => f.Loser));
            order.AddRange(Competition.Standings(c, region.Code).Select(r => r.TeamId).Where(id => !order.Contains(id)));
            for (var i = 0; i < order.Count && i < e.LeaguePrizes.Length; i++)
                if (c.Teams.TryGetValue(order[i], out var t)) PayPrize(ctx, c, t, "Prêmio da liga", e.LeaguePrizes[i]);

            var champion = c.Teams[final.Winner];
            Board.AddPrestige(champion, ctx.Config.Board.PrestigeRegionalChampion);
            champion.Titles++;
            c.Champions.Add((c.Season, $"Liga {region.Code}", champion.Id));
            if (champion.IsHuman) c.Message(InboxKind.Resultado, "Campeões regionais!", $"Vaga direta no The International.");
        }
    }

    /// <summary>O time recebe o prêmio e repassa a parte do elenco (bônus por título), que levanta a moral.</summary>
    private static void PayPrize(CareerContext ctx, CareerState c, Team t, string category, double prize)
    {
        var share = ctx.Config.Economy.PrizeShareToPlayers;
        Economy.Post(c, t, category, prize);
        if (share <= 0) return;
        Economy.Post(c, t, "Bônus do elenco", -prize * share);
        foreach (var id in t.Roster.Where(c.Players.ContainsKey))
            c.Players[id].Morale = Math.Min(100, c.Players[id].Morale + 3);
    }

    private static void CloseQualifier(CareerContext ctx, CareerState c)
    {
        Competition.FinishQualifier(c);
        foreach (var id in c.TiTeams) Board.AddPrestige(c.Teams[id], ctx.Config.Board.PrestigeTiQualified);
        if (c.TiTeams.Contains(c.HumanTeamId))
            c.Message(InboxKind.Resultado, "Classificados para o The International", $"{c.TiTeams.Count} times confirmados.");
    }

    /// <summary>Semana 25: colocação final, prêmios e prestígio do TI; o campeão ganha o Aegis.</summary>
    private static void CloseInternational(CareerContext ctx, CareerState c)
    {
        var e = ctx.Config.Economy;
        var b = ctx.Config.Board;
        var placements = Competition.TiPlacements(c);
        foreach (var (id, place) in placements)
        {
            c.TiPlacement[id] = place;
            if (!c.Teams.TryGetValue(id, out var t)) continue;
            PayPrize(ctx, c, t, "Prêmio do TI", e.TiPrizes[Math.Min(place, e.TiPrizes.Length) - 1]);
            if (place <= 8) Board.AddPrestige(t, b.PrestigeTiTop8);
            if (place == 1)
            {
                Board.AddPrestige(t, b.PrestigeTiChampion);
                t.Aegis++;
                t.Titles++;
                c.Champions.Add((c.Season, "The International", id));
            }
        }
        var winner = placements.FirstOrDefault(kv => kv.Value == 1).Key;
        if (winner > 0) c.Message(InboxKind.Resultado, $"{c.Teams[winner].Name} vence o The International {c.Season}", "O Aegis vai para o histórico do time.");
    }
}
