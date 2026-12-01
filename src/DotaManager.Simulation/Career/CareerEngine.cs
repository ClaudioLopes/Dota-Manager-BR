using DotaManager.Domain.Career;
using DotaManager.Domain.Draft;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Draft;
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
    /// <summary>Com interferência "ao vivo", a semana para no draft do time humano.</summary>
    public bool AllowLiveDraft { get; init; }
}

/// <summary>Resultado de um avanço: semana concluída, ou pausada esperando o draft ao vivo.</summary>
public sealed record WeekReport(
    int Season, int Week, string Phase, bool Completed, IReadOnlyList<int> FixtureIds, IReadOnlyList<int> HumanReportIds, int NewMessages)
{
    public bool AwaitingDraft => !Completed;
}

/// <summary>
/// Resolve uma semana na ordem da seção 2: decisões (IA), treino, partidas, depois finanças e moral.
/// Tudo que o jogador decide acontece antes; durante a resolução o único input é o draft ao vivo, se ele escolheu
/// conduzir: a semana pausa no jogo dele (<see cref="CareerState.LiveGame"/>) e continua no próximo avanço.
/// </summary>
public static class CareerEngine
{
    public static WeekReport AdvanceWeek(CareerContext ctx, CareerState c, AdvanceOptions? options = null)
    {
        options ??= new AdvanceOptions();
        var season = c.Season;
        var weekNumber = c.Week;
        var phase = Competition.WeekPhase(ctx, c.Week);
        if (c.LiveGame is not null)
            throw new InvalidOperationException(c.LiveGame.DraftDone
                ? "Há uma partida ao vivo em andamento: termine a partida primeiro."
                : "Há um draft ao vivo em andamento: termine o draft primeiro.");

        var week = c.PendingWeek ?? BeginWeek(ctx, c, options);
        c.PendingWeek = week;

        if (!PlayFixtures(ctx, c, week, options))
            return new WeekReport(season, weekNumber, phase, false, week.PlayedFixtures.ToList(), week.HumanReports.ToList(), c.Inbox.Count - week.InboxBefore);

        FinishWeek(ctx, c, week, options);
        c.PendingWeek = null;
        return new WeekReport(season, weekNumber, phase, true, week.PlayedFixtures, week.HumanReports, c.Inbox.Count - week.InboxBefore);
    }

    private static SeededRandom WeekRng(CareerState c, int salt) =>
        // HashCode.Combine muda a cada processo: o seed tem de ser fixo para a carreira ser reproduzível.
        new(unchecked(c.Seed * 1_000_003 + c.Season * 1_009 + c.Week * 31 + salt * 7_919));

    // ---------- 1. Abrir a semana: decisões, fases novas, treino ----------

    private static WeekState BeginWeek(CareerContext ctx, CareerState c, AdvanceOptions options)
    {
        var cfg = ctx.Config;
        var rng = WeekRng(c, 1);
        var week = new WeekState { InboxBefore = c.Inbox.Count };

        if (c.Fired && options.Autopilot && options.RehireWhenFired)
        {
            c.Fired = false;
            c.BoardConfidence = 50;
            c.Message(InboxKind.Diretoria, "Novo manager contratado", "A simulação segue com um novo manager.");
        }

        var window = cfg.Calendar.TransferWindows.Contains(c.Week);
        var offSeason = c.Week >= cfg.Calendar.OffSeasonStart;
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

        Competition.PrepareWeek(ctx, c, rng);
        Competition.Progress(ctx, c, rng);
        foreach (var team in c.Teams.Values.OrderBy(t => t.Id)) WeeklyCare.Train(ctx, c, team, rng, week);
        return week;
    }

    // ---------- 2. Partidas ----------

    /// <summary>Joga o que falta. Retorna false se parou no draft ao vivo do time humano.</summary>
    private static bool PlayFixtures(CareerContext ctx, CareerState c, WeekState week, AdvanceOptions options)
    {
        var rng = WeekRng(c, 2 + c.Fixtures.Count);
        while (true)
        {
            var pending = c.Fixtures.Where(f => f.Season == c.Season && f.Week == c.Week && !f.Played).OrderBy(f => f.Id).ToList();
            if (pending.Count == 0)
            {
                if (!Competition.Progress(ctx, c, rng)) return true;
                continue;
            }
            foreach (var f in pending)
            {
                var human = f.TeamA == c.HumanTeamId || f.TeamB == c.HumanTeamId;
                // Jogo do humano pausa a semana: draft ao vivo ("Ao vivo") ou só a partida ao vivo (WatchLive).
                if (human && options.AllowLiveDraft && !options.Autopilot
                    && (c.HumanTeam.Guidelines.Level == DraftInterference.AoVivo || c.WatchLive))
                {
                    StartLiveGame(ctx, c, f, week);
                    return false;
                }
                SeriesPlayer.Play(ctx, c, f, week, options.NarrateHuman && human);
                AfterSeries(ctx, c, f, week);
            }
        }
    }

    // ---------- Draft ao vivo (seção 6.5) ----------

    private static void StartLiveGame(CareerContext ctx, CareerState c, Fixture f, WeekState week)
    {
        var s = SeriesPlayer.Prepare(c, f);
        c.LiveGame = new LiveGame
        {
            FixtureId = f.Id, GameNumber = s.GameNumber, RadiantTeamId = s.Radiant.Id, DireTeamId = s.Dire.Id,
            FirstPickSide = s.FirstPickSide, HumanSide = s.Radiant.Id == c.HumanTeamId ? 0 : 1, Seed = s.Seed,
            RadiantLineup = s.RadiantLineup.Select(p => p.Id).ToArray(), DireLineup = s.DireLineup.Select(p => p.Id).ToArray(),
        };
        var engine = LiveDraft(ctx, c);
        if (c.HumanTeam.Guidelines.Level == DraftInterference.AoVivo)
        {
            c.LiveGame.HumanDrafted = true;
            AutoStepOpponent(c, engine);
            return;
        }
        // Sem draft ao vivo: os dois capitães fazem o draft (o do humano com as diretrizes) e a partida começa ao vivo.
        var live = c.LiveGame;
        while (!engine.IsComplete)
        {
            var action = engine.AiAct(new SeededRandom(live.Seed + engine.StepIndex * 7_919));
            live.Actions.Add(new LiveDraftAction(action.HeroIndex, action.Slot, false));
        }
        live.DraftDone = true;
    }

    /// <summary>Reconstrói o draft ao vivo repetindo as ações já feitas.</summary>
    public static DraftEngine LiveDraft(CareerContext ctx, CareerState c)
    {
        var live = c.LiveGame ?? throw new InvalidOperationException("Nenhum draft ao vivo em andamento.");
        var s = SeriesPlayer.FromLive(c, live);
        var engine = SeriesPlayer.CreateDraft(ctx, c, s, c.PendingWeek ?? new WeekState());
        foreach (var a in live.Actions) engine.Apply(a.HeroIndex, a.Slot, a.ByHuman);
        return engine;
    }

    private static void AutoStepOpponent(CareerState c, DraftEngine engine)
    {
        var live = c.LiveGame!;
        while (!engine.IsComplete && engine.CurrentSide != live.HumanSide)
        {
            var action = engine.AiAct(new SeededRandom(live.Seed + engine.StepIndex * 7_919));
            live.Actions.Add(new LiveDraftAction(action.HeroIndex, action.Slot, false));
        }
    }

    /// <summary>
    /// O manager escolhe um ban ou pick (heroId; slot = posição 0–4 para pick). O capitão adversário responde até
    /// ser a vez do manager de novo. Quando o draft acaba, começa a partida ao vivo (minuto 0).
    /// </summary>
    public static (bool GameFinished, string Message) ApplyLiveAction(CareerContext ctx, CareerState c, int heroId, int slot)
    {
        var live = c.LiveGame ?? throw new InvalidOperationException("Nenhum draft ao vivo em andamento.");
        var engine = LiveDraft(ctx, c);
        if (engine.IsComplete) throw new InvalidOperationException("O draft já terminou.");
        if (engine.CurrentSide != live.HumanSide) throw new InvalidOperationException("Não é a sua vez.");
        var hero = ctx.Meta.IndexOf(heroId);
        if (hero < 0) throw new InvalidOperationException("Herói desconhecido.");

        var action = engine.Apply(hero, engine.CurrentStep.IsPick ? slot : -1, byHuman: true);
        live.Actions.Add(new LiveDraftAction(action.HeroIndex, action.Slot, true));
        AutoStepOpponent(c, engine);
        if (!engine.IsComplete) return (false, "OK");
        live.DraftDone = true;
        live.Revealed = 0;
        return (true, "A partida começou.");
    }

    // ---------- Partida ao vivo: chamadas táticas ----------

    private static IReadOnlyList<StanceOrder> Orders(LiveGame live) =>
        live.Calls.Select(x => new StanceOrder(live.HumanSide, x.Minute, x.Stance)).ToList();

    private static LiveGame LiveMatchOrThrow(CareerState c) =>
        c.LiveGame is { DraftDone: true } live ? live : throw new InvalidOperationException("Nenhuma partida ao vivo em andamento.");

    /// <summary>A partida inteira com as chamadas feitas até agora (só os minutos já revelados podem ser mostrados).</summary>
    public static MatchResult LiveMatch(CareerContext ctx, CareerState c)
    {
        var live = LiveMatchOrThrow(c);
        var s = SeriesPlayer.FromLive(c, live);
        var draft = LiveDraft(ctx, c).Result();
        return MatchEngine.Simulate(SeriesPlayer.MatchSetupFor(s, draft, narrate: true, Orders(live)), ctx.Meta, ctx.Balance.Match);
    }

    public static MatchStance CurrentStance(CareerState c) => c.LiveGame?.Calls.LastOrDefault()?.Stance ?? MatchStance.Equilibrado;

    /// <summary>Revela a partida até o minuto pedido. No fim, registra o resultado e devolve a mensagem final.</summary>
    public static (bool Finished, string Message) AdvanceLiveMatch(CareerContext ctx, CareerState c, double toMinute)
    {
        var live = LiveMatchOrThrow(c);
        var match = LiveMatch(ctx, c);
        live.Revealed = Math.Max(live.Revealed, Math.Min(toMinute, match.DurationMin));
        return live.Revealed >= match.DurationMin ? (true, FinishLiveMatch(ctx, c)) : (false, "OK");
    }

    /// <summary>
    /// Chamada tática no minuto em que o manager está assistindo: vale para o que acontece depois dele.
    /// O que já foi mostrado não muda, porque a partida é refeita com o mesmo seed.
    /// </summary>
    public static string CallStance(CareerContext ctx, CareerState c, MatchStance stance, double minute)
    {
        var live = LiveMatchOrThrow(c);
        var cfg = ctx.Balance.Match;
        if (live.Calls.Count >= cfg.Stances.MaxCalls) throw new InvalidOperationException($"Você já usou as {cfg.Stances.MaxCalls} chamadas deste jogo.");
        if (minute < cfg.LaningEndMinute) throw new InvalidOperationException($"As chamadas valem depois da fase de rotas (minuto {cfg.LaningEndMinute:0}).");
        if (minute > live.Revealed + 0.01) throw new InvalidOperationException("Esse minuto ainda não aconteceu.");
        if (live.Calls.Count > 0 && minute < live.Calls[^1].Minute) throw new InvalidOperationException("Já houve uma chamada depois desse minuto.");
        if (CurrentStance(c) == stance) throw new InvalidOperationException("O time já está jogando assim.");
        var match = LiveMatch(ctx, c);
        if (minute >= match.DurationMin) throw new InvalidOperationException("A partida já acabou.");

        live.Calls.Add(new TacticalCall(Math.Round(minute, 2), stance));
        // O que vem depois do minuto da chamada é refeito: nada além dele estava decidido.
        live.Revealed = minute;
        if (c.Players.TryGetValue(c.HumanTeam.CaptainId, out var captain))
        {
            var loss = cfg.Stances.CaptainMoralePerCall * (captain.Has(Trait.Teimoso) ? 2 : 1);
            captain.Morale = Math.Clamp(captain.Morale + loss, 0, 100);
        }
        return $"Chamada: {StanceName(stance)}. Restam {cfg.Stances.MaxCalls - live.Calls.Count}.";
    }

    public static string StanceName(MatchStance s) => s switch
    {
        MatchStance.Lutar => "forçar lutas",
        MatchStance.Objetivos => "jogar por objetivos",
        MatchStance.Farmar => "farmar e esperar o late game",
        _ => "jogo equilibrado",
    };

    /// <summary>Fecha a partida ao vivo: registra o resultado (com as chamadas), moral, e a série segue.</summary>
    public static string FinishLiveMatch(CareerContext ctx, CareerState c)
    {
        var live = LiveMatchOrThrow(c);
        var week = c.PendingWeek!;
        var s = SeriesPlayer.FromLive(c, live);
        var result = SeriesPlayer.Finish(ctx, c, s, LiveDraft(ctx, c).Result(), week, narrate: true, Orders(live));
        if (live.HumanDrafted) LiveDraftMorale(ctx, c, result.Winner == live.HumanSide);
        c.LiveGame = null;
        if (s.Fixture.Played) AfterSeries(ctx, c, s.Fixture, week);
        return result.Winner == live.HumanSide ? "Vitória!" : "Derrota.";
    }

    /// <summary>Interferir ao vivo custa moral do capitão (seção 6.2); 3 derrotas seguidas e ele pede autonomia.</summary>
    private static void LiveDraftMorale(CareerContext ctx, CareerState c, bool won)
    {
        var team = c.HumanTeam;
        if (!c.Players.TryGetValue(team.CaptainId, out var captain)) return;
        var loss = captain.Has(Trait.Teimoso) || captain.Has(Trait.LiderNato) ? 4.0 : 2.0;
        if ((team.Coach?.PeopleManagement ?? 10) >= 14) loss *= 0.7;
        captain.Morale = Math.Clamp(captain.Morale - loss, 0, 100);
        c.LiveDraftLossStreak = won ? 0 : c.LiveDraftLossStreak + 1;
        if (c.LiveDraftLossStreak == 3)
            c.Message(InboxKind.Moral, $"{captain.Nick} pede autonomia no draft",
                "Três derrotas seguidas com você conduzindo o draft. O capitão quer voltar a decidir (recusar custa moral).");
    }

    // ---------- Pós-série ----------

    private static void AfterSeries(CareerContext ctx, CareerState c, Fixture f, WeekState week)
    {
        var b = ctx.Config.Board;
        var e = ctx.Config.Economy;
        week.PlayedFixtures.Add(f.Id);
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
            // Diretriz "livre": o capitão gosta da autonomia (+1 por série, seção 6.2).
            if (human.Guidelines.Level == DraftInterference.Livre && c.Players.TryGetValue(human.CaptainId, out var cap))
                cap.Morale = Math.Min(100, cap.Morale + 1);
            var opponent = c.Teams[f.TeamA == human.Id ? f.TeamB : f.TeamA];
            var (mine, theirs) = f.TeamA == human.Id ? (f.WinsA, f.WinsB) : (f.WinsB, f.WinsA);
            var won = f.Winner == human.Id;
            var factor = won ? "" : f.Games.Last(g => g.Winner != human.Id).KeyFactor;
            c.Message(InboxKind.Resultado, $"{(won ? "Vitória" : "Derrota")} {mine}x{theirs} contra {opponent.Name} ({f.Stage})", factor);
        }
    }

    // ---------- 3. Fechar a semana ----------

    private static void FinishWeek(CareerContext ctx, CareerState c, WeekState week, AdvanceOptions options)
    {
        var cal = ctx.Config.Calendar;
        var rng = WeekRng(c, 3);
        WeeklyFinances(ctx, c);
        WeeklyCare.EndOfWeek(ctx, c, rng, week);
        Scouting.Observe(ctx, c, week);
        if (!options.Autopilot) Renewal.Warn(ctx, c);
        Sponsors.Deadline(ctx, c);

        if (c.Week == cal.PlayoffFinalWeek) CloseRegionalSeason(ctx, c);
        if (c.Week == cal.QualifierWeeks[^1]) CloseQualifier(ctx, c);
        if (c.Week == cal.TiPlayoffWeeks[^1]) CloseInternational(ctx, c);
        if (c.Week == cal.OffSeasonStart)
            foreach (var team in c.Teams.Values.Where(t => !t.IsHuman || options.Autopilot)) AiManager.Renewals(ctx, c, team, rng);

        if (c.Week >= cal.SeasonWeeks) OffSeason.Rollover(ctx, c, rng);
        else c.Week++;
        // Propostas da IA pelos jogadores do humano chegam para a semana que começa (RNG próprio: não mexe no resto).
        if (!options.Autopilot) IncomingOffers.Generate(ctx, c, WeekRng(c, 4));
    }

    private static void WeeklyFinances(CareerContext ctx, CareerState c)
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
            c.Champions.Add(new ChampionEntry(c.Season, $"Liga {region.Code}", champion.Id));
            if (champion.IsHuman) c.Message(InboxKind.Resultado, "Campeões regionais!", "Vaga direta no The International.");
        }
        SecondDivision.CloseSeason(ctx, c, (t, category, prize) => PayPrize(ctx, c, t, category, prize));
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
                c.Champions.Add(new ChampionEntry(c.Season, "The International", id));
            }
        }
        var winner = placements.FirstOrDefault(kv => kv.Value == 1).Key;
        if (winner > 0) c.Message(InboxKind.Resultado, $"{c.Teams[winner].Name} vence o The International {c.Season}", "O Aegis vai para o histórico do time.");
    }
}
