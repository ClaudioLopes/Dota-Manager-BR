using DotaManager.Contracts;
using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Career;
using DotaManager.Simulation.Draft;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Api;

/// <summary>Domínio → DTOs da API.</summary>
public static class Mapping
{
    public static TeamRefDto Ref(CareerState c, int teamId) =>
        c.Teams.TryGetValue(teamId, out var t) ? new TeamRefDto(t.Id, t.Name, t.Tag, t.Region) : new TeamRefDto(teamId, "(time extinto)", "—", "");

    public static FixtureDto Fixture(CareerState c, Fixture f) => new(
        f.Id, f.Season, f.Week, f.Tournament.ToString(), f.Region, f.Stage, Ref(c, f.TeamA), Ref(c, f.TeamB), f.BestOf,
        f.WinsA, f.WinsB, f.Played, f.Played ? f.Winner : null,
        f.Games.Select((g, i) => new GameDto(g.Winner, g.DurationMin, g.KillsA, g.KillsB, g.KeyFactor,
            c.MatchReports.Any(r => r.Id == SeriesPlayer.ReportId(f, i + 1)) ? SeriesPlayer.ReportId(f, i + 1) : null)).ToList());

    public static InboxDto Inbox(InboxMessage m, int index) => new(index, m.Season, m.Week, m.Kind.ToString(), m.Title, m.Body, m.Read);

    public static DashboardDto Dashboard(GameServices g, CareerState c, int careerId)
    {
        var ctx = g.ContextFor(c);
        var t = c.HumanTeam;
        var mine = c.Fixtures.Where(f => f.Season == c.Season && (f.TeamA == t.Id || f.TeamB == t.Id)).ToList();
        var next = mine.Where(f => !f.Played && f.Week >= c.Week).OrderBy(f => f.Week).ThenBy(f => f.Id).FirstOrDefault();
        var recent = c.Fixtures.Where(f => f.Played && (f.TeamA == t.Id || f.TeamB == t.Id)).OrderByDescending(f => f.Season).ThenByDescending(f => f.Id).Take(5);
        var standings = Competition.Standings(c, t.Region, t.Division).Select(r => r.TeamId).ToList();
        return new DashboardDto(
            careerId, c.Season, c.Week, Competition.WeekPhase(ctx, c.Week), Ref(c, t.Id), Math.Round(t.Cash), t.WeeklySponsor,
            Economy.WeeklyExpenses(c, t), Math.Round(t.Prestige, 1), Math.Round(c.BoardConfidence), Board.Describe(c.Goal), c.Fired,
            ctx.Config.Calendar.TransferWindows.Contains(c.Week), c.LiveGame is not null, Math.Round(t.Teamplay), Math.Round(t.MetaFamiliarity),
            standings.IndexOf(t.Id) + 1, next is null ? null : Fixture(c, next), recent.Select(f => Fixture(c, f)).ToList(),
            c.Inbox.Count(m => !m.Read), c.Inbox.Select(Inbox).Reverse().Take(6).ToList(), c.MetaPatch,
            IncomingOffers.Pending(c).Count(), Sponsors.ChoicePending(ctx, c), Renewal.Expiring(c, t).Count(),
            c.Sponsor?.Season == c.Season ? c.Sponsor.Name : null, t.Division, c.LiveGame is { DraftDone: true }, c.WatchLive);
    }

    public static PlayerDto Player(GameServices g, CareerState c, Player p)
    {
        var ctx = g.ContextFor(c);
        var team = c.TeamOf(p.Id);
        var contract = c.Contracts.GetValueOrDefault(p.Id);
        // Potencial escondido (seção 5.5): a faixa estreita com as semanas que o scout observou o jogador.
        var mine = team?.IsHuman == true;
        var (potMin, potMax) = Scouting.PotentialRange(ctx, c, p);
        var canRenew = mine && contract is not null && contract.EndSeason <= c.Season;
        return new PlayerDto(
            p.Id, p.Nick, p.RealName, p.Nationality, p.Age, p.Position, p.Archetype, Math.Round(ctx.Overall(p), 1),
            PlayerAttributes.All.ToDictionary(a => a.ToString(), a => p.Attributes.Display(a)),
            potMin, potMax,
            Math.Round(p.Morale), Math.Round(p.Fatigue), p.Form, p.Traits.Select(x => x.ToString()).ToList(),
            p.HeroPool.OrderByDescending(h => h.Mastery).Select(h => new HeroPoolDto(h.HeroId, g.HeroName(h.HeroId), g.HeroIcon(h.HeroId),
                g.Hero(h.HeroId)?.Tier.ToString() ?? "?", Math.Round(h.Mastery), h.IsSignature)).ToList(),
            contract is null ? null : new ContractDto(contract.WeeklySalary, contract.EndSeason, contract.PromisedRole.ToString(), contract.Origin),
            team is null ? null : Ref(c, team.Id), Economy.MarketValue(ctx, p), Economy.SalaryDemand(ctx, p),
            c.Unavailable.GetValueOrDefault(p.Id),
            c.ScoutWeeks.GetValueOrDefault(p.Id), c.ScoutWatch.Contains(p.Id), canRenew,
            canRenew ? Renewal.MinimumSalary(ctx, p, contract!.PromisedRole) : null, c.ForSale.Contains(p.Id));
    }

    public static CoachDto Coach(Coach k) => new(k.Name, k.Quality, k.Draft, k.PeopleManagement, k.WeeklySalary);

    public static SponsorDealDto Sponsor(SponsorDeal s) =>
        new(s.Id, s.Name, s.Weekly, s.Goal is { } g ? Board.Describe(g) : null, s.Bonus, s.Paid);

    public static ReceivedOfferDto Offer(GameServices g, CareerState c, ReceivedOffer o) => new(
        o.Id, Player(g, c, c.Players[o.PlayerId]), Ref(c, o.FromTeamId), o.Fee, o.Salary, o.Week, o.ExpiresWeek,
        o.Status == OfferStatus.Pendente && (o.Season != c.Season || o.ExpiresWeek < c.Week) ? "Expirada" : o.Status.ToString());

    public static ScoutReportDto Scout(GameServices g, CareerState c, ScoutReport r)
    {
        ScoutHeroDto Hero(ScoutHero h) => new(h.HeroId, g.HeroName(h.HeroId), g.HeroIcon(h.HeroId), h.Count, h.Wins);
        return new ScoutReportDto(Ref(c, r.TeamId), r.StyleLabel, r.Strength, r.SeriesWins, r.SeriesLosses, r.GamesAnalysed,
            r.TopPicks.Select(Hero).ToList(), r.TopBans.Select(Hero).ToList(), r.Lineup.Select(id => Player(g, c, c.Players[id])).ToList());
    }

    public static TeamDto Team(GameServices g, CareerState c, Team t) => new(
        Ref(c, t.Id),
        t.Roster.Where(c.Players.ContainsKey).Select(id => Player(g, c, c.Players[id])).OrderBy(p => p.Position).ToList(),
        t.Starters, t.CaptainId,
        Enum.GetValues<TrainingType>().ToDictionary(x => x.ToString(), t.Training.Of),
        new GuidelinesDto(t.Guidelines.Level.ToString(), t.Guidelines.PriorityBans, t.Guidelines.Style.ToString()),
        t.Coach is null ? null : Coach(t.Coach),
        Math.Round(t.Cash), t.WeeklySponsor, Economy.WeeklyExpenses(c, t), Math.Round(t.Teamplay), Math.Round(t.MetaFamiliarity), t.Titles, t.Aegis);

    public static MatchReportDto Report(GameServices g, CareerState c, MatchReport r)
    {
        IReadOnlyList<ReportPlayerDto> Side(int s) => Enumerable.Range(0, 5).Select(slot => new ReportPlayerDto(
            r.PlayerNicks[s][slot], r.PicksHeroIds[s][slot], g.HeroName(r.PicksHeroIds[s][slot]), g.HeroIcon(r.PicksHeroIds[s][slot]),
            r.PlayerKills[s][slot], r.PlayerDeaths[s][slot])).ToList();
        return new MatchReportDto(
            r.Id, r.FixtureId, r.GameNumber, r.Season, r.Week, r.Stage, Ref(c, r.RadiantTeamId), Ref(c, r.DireTeamId), r.WinnerTeamId,
            r.DurationMin, r.Kills, [Side(0), Side(1)], [r.BansHeroIds[0], r.BansHeroIds[1]],
            [r.BansHeroIds[0].Select(g.HeroName).ToList(), r.BansHeroIds[1].Select(g.HeroName).ToList()],
            r.DraftScore, r.FirstPickSide, r.KeyFactor, r.Factors,
            r.Events.Select(e => new ReportEventDto(e.Clock, e.Kind, e.Side, e.Text, e.Minute, e.KillsR, e.KillsD, e.NetWorth)).ToList(),
            r.DraftLog.Select(x => new DraftLogDto(x.Side, x.IsPick, x.HeroId, g.HeroName(x.HeroId), g.HeroImage(x.HeroId), g.HeroIcon(x.HeroId), x.Slot)).ToList());
    }

    private static readonly StanceOptionDto[] StanceOptions =
    [
        new("Equilibrado", "Equilibrado", "Sem pedido especial: o time joga do jeito dele."),
        new("Lutar", "Forçar lutas", "Mais lutas e caçadas, menos farm. Bom quando o time luta melhor ou está na frente no meio do jogo."),
        new("Objetivos", "Objetivos", "Mais push, Roshan e tentativas de high ground (aceita cerco mais arriscado). Bom para fechar o jogo na frente."),
        new("Farmar", "Farmar e esperar", "Menos lutas, mais farm seguro e high ground adiado. Bom atrás no ouro com heróis de late game."),
    ];

    public static LiveMatchDto LiveMatch(GameServices g, CareerState c, Simulation.Match.MatchResult match, int laningEnd, int maxCalls)
    {
        var live = c.LiveGame!;
        var f = c.Fixtures.First(x => x.Id == live.FixtureId);
        var meta = g.ContextFor(c).Meta;
        int[][] lineups = [live.RadiantLineup, live.DireLineup];
        IReadOnlyList<LivePickDto> Picks(int side) => Enumerable.Range(0, 5).Select(slot =>
        {
            var heroId = meta.HeroIds[match.Draft.Picks[side][slot]];
            return new LivePickDto(c.Players[lineups[side][slot]].Nick, g.HeroName(heroId), g.HeroIcon(heroId));
        }).ToList();
        var events = match.Events.Where(e => e.Minute <= live.Revealed)
            .Select(e => new ReportEventDto(e.Clock, e.Kind.ToString(), e.Side, e.Text, e.Minute, e.Score[0], e.Score[1], Math.Round(e.NetWorthDiff)))
            .ToList();
        var stance = CareerEngine.CurrentStance(c);
        return new LiveMatchDto(
            f.Id, live.GameNumber, SeriesPlayer.ReportId(f, live.GameNumber), f.Stage, Ref(c, live.RadiantTeamId), Ref(c, live.DireTeamId),
            live.HumanSide, $"{Ref(c, f.TeamA).Name} {f.WinsA} x {f.WinsB} {Ref(c, f.TeamB).Name}", Math.Round(live.Revealed, 2), laningEnd,
            events, [Picks(0), Picks(1)], stance.ToString(), maxCalls - live.Calls.Count,
            live.Calls.Select(x => new TacticalCallDto(x.Minute, x.Stance.ToString(), CareerEngine.StanceName(x.Stance))).ToList(), StanceOptions);
    }

    public static LiveDraftDto LiveDraft(GameServices g, CareerState c, DraftEngine engine)
    {
        var live = c.LiveGame!;
        var meta = g.ContextFor(c).Meta;
        var f = c.Fixtures.First(x => x.Id == live.FixtureId);
        var humanLineup = (live.HumanSide == 0 ? live.RadiantLineup : live.DireLineup).Select(id => c.Players[id]).ToArray();
        int[][] lineups = [live.RadiantLineup, live.DireLineup];
        var result = engine.Result();
        IReadOnlyList<DraftSlotDto> Picks(int side) => Enumerable.Range(0, 5).Select(slot =>
        {
            var h = result.Picks[side][slot];
            var heroId = h >= 0 ? meta.HeroIds[h] : 0;
            return new DraftSlotDto(slot, c.Players[lineups[side][slot]].Nick, heroId, h >= 0 ? meta.Names[h] : "", heroId > 0 ? g.HeroIcon(heroId) : "");
        }).ToList();

        var complete = engine.IsComplete;
        var suggestions = complete || engine.CurrentSide != live.HumanSide ? [] : engine.Suggest(live.HumanSide)
            .Select(s => new DraftSuggestionDto(meta.HeroIds[s.HeroIndex], meta.Names[s.HeroIndex], s.Slot, Math.Round(s.Score, 1), s.Reason)).ToList();
        var heroes = Enumerable.Range(0, meta.Count).Select(h =>
        {
            var info = g.Hero(meta.HeroIds[h]);
            return new DraftHeroDto(meta.HeroIds[h], meta.Names[h], info?.ImgUrl ?? "", info?.IconUrl ?? "", meta.Tiers[h].ToString(),
                Math.Round(meta.Power[h], 1), Enumerable.Range(1, 5).Where(p => meta.IsViable(h, p)).ToArray(), engine.IsAvailable(h),
                humanLineup.Select(p => Math.Round(p.MasteryOf(meta.HeroIds[h]))).ToArray());
        }).OrderBy(x => x.Tier).ThenByDescending(x => x.Power).ToList();

        var step = complete ? null : engine.CurrentStep;
        var (winsA, winsB) = (f.WinsA, f.WinsB);
        return new LiveDraftDto(
            f.Id, live.GameNumber, f.Stage, live.HumanSide, Ref(c, live.RadiantTeamId), Ref(c, live.DireTeamId), live.FirstPickSide,
            engine.StepIndex, g.ContextFor(c).DraftOrder.Count, complete ? -1 : engine.CurrentSide, step is null ? "" : step.IsPick ? "pick" : "ban",
            step?.Phase ?? 3, complete,
            [result.Bans[0].Select(h => meta.HeroIds[h]).ToList(), result.Bans[1].Select(h => meta.HeroIds[h]).ToList()],
            [Picks(0), Picks(1)], suggestions, [Math.Round(result.Score[0], 1), Math.Round(result.Score[1], 1)], heroes,
            $"{Ref(c, f.TeamA).Name} {winsA} x {winsB} {Ref(c, f.TeamB).Name}");
    }
}
