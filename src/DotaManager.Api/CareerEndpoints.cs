using System.Text.RegularExpressions;
using DotaManager.Application.Career;
using DotaManager.Contracts;
using DotaManager.Domain.Career;
using DotaManager.Domain.Draft;
using DotaManager.Simulation.Career;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Api;

/// <summary>
/// Endpoints REST da carreira (DESIGN.md 9.3), prefixo /api/careers/{careerId}. Sem login no MVP: o navegador gera
/// uma chave e a manda no cabeçalho X-Owner-Key; cada carreira só responde para a chave que a criou.
/// </summary>
public static partial class CareerEndpoints
{
    public const string OwnerHeader = "X-Owner-Key";

    [GeneratedRegex("^[A-Za-z0-9-]{16,64}$")]
    private static partial Regex OwnerKeyFormat();

    private static string? Owner(HttpContext http) =>
        http.Request.Headers.TryGetValue(OwnerHeader, out var v) && OwnerKeyFormat().IsMatch(v.ToString()) ? v.ToString() : null;

    private static readonly IResult MissingOwner =
        Results.BadRequest(new CommandResultDto(false, $"Cabeçalho {OwnerHeader} ausente ou inválido."));

    public static void MapCareerEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/regions", (GameServices g) =>
            g.Ctx.Config.World.Regions.Select(r => new RegionDto(r.Code, r.Name)));

        api.MapGet("/careers", async (HttpContext http, ICareerStore store, CancellationToken ct) =>
            Owner(http) is not { } owner ? MissingOwner
                : Results.Ok((await store.ListAsync(owner, ct)).Select(s => new CareerSummaryDto(s.Id, s.Name, s.TeamName, s.Region, s.Season, s.Week))));

        api.MapPost("/careers", async (NewCareerRequest req, HttpContext http, GameServices g, ICareerStore store, CancellationToken ct) =>
        {
            if (Owner(http) is not { } owner) return MissingOwner;
            if (!g.Ctx.Config.World.Regions.Any(r => r.Code == req.Region)) return Results.BadRequest(new CommandResultDto(false, "Região inválida."));
            if (!Enum.TryParse<Difficulty>(req.Difficulty, true, out var difficulty)) return Results.BadRequest(new CommandResultDto(false, "Dificuldade inválida."));
            g.RefreshLatest();
            var career = new CareerService(g.Ctx).NewCareer(new NewCareerOptions
            {
                Seed = req.Seed ?? Random.Shared.Next(1, int.MaxValue), Difficulty = difficulty, Region = req.Region,
                TeamName = string.IsNullOrWhiteSpace(req.TeamName) ? null : req.TeamName.Trim(),
                TeamTag = string.IsNullOrWhiteSpace(req.TeamTag) ? null : req.TeamTag.Trim().ToUpperInvariant(),
            });
            career.MetaSnapshotId = g.Snapshot.Id;
            var id = await store.CreateAsync(career, career.HumanTeam.Name, owner, ct);
            return Results.Ok(new CareerSummaryDto(id, career.HumanTeam.Name, career.HumanTeam.Name, career.HumanTeam.Region, career.Season, career.Week));
        });

        var c = api.MapGroup("/careers/{careerId:int}");

        c.MapGet("/dashboard", (int careerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => Mapping.Dashboard(g, career, careerId)));

        c.MapGet("/team", (int careerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => Mapping.Team(g, career, career.HumanTeam)));

        c.MapGet("/teams/{teamId:int}", (int careerId, int teamId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => career.Teams.TryGetValue(teamId, out var t) ? Mapping.Team(g, career, t) : throw new KeyNotFoundException("Time não existe")));

        // Mercado: /players?free=true&position=2&search=nick
        c.MapGet("/players", (int careerId, bool? free, int? position, string? search, int? take, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career =>
            {
                var ctx = g.ContextFor(career);
                IEnumerable<DotaManager.Domain.Players.Player> q = free == true ? career.FreeAgents : career.Players.Values;
                if (position is >= 1 and <= 5) q = q.Where(p => p.Position == position);
                if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Nick.Contains(search, StringComparison.OrdinalIgnoreCase));
                q = q.Where(p => !career.HumanTeam.Roster.Contains(p.Id));
                return q.OrderByDescending(p => ctx.Overall(p)).Take(Math.Clamp(take ?? 60, 1, 200)).Select(p => Mapping.Player(g, career, p)).ToList();
            }));

        c.MapGet("/players/{playerId:int}", (int careerId, int playerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => career.Players.TryGetValue(playerId, out var p) ? Mapping.Player(g, career, p) : throw new KeyNotFoundException("Jogador não existe")));

        c.MapPost("/offers", (int careerId, OfferRequest req, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career =>
            {
                if (!Enum.TryParse<ContractRole>(req.Role, true, out var role)) return CommandResult.Fail("Papel inválido (Titular ou Reserva).");
                return g.ServiceFor(career).MakeOffer(career, new Offer(req.PlayerId, req.WeeklySalary, req.Seasons, role, req.TransferFee));
            }));

        c.MapPost("/renew", (int careerId, RenewRequest req, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career =>
                Enum.TryParse<ContractRole>(req.Role, true, out var role)
                    ? g.ServiceFor(career).RenewContract(career, req.PlayerId, req.WeeklySalary, req.Seasons, role)
                    : CommandResult.Fail("Papel inválido (Titular ou Reserva).")));

        // Propostas da IA pelos seus jogadores (as da temporada, mais recentes primeiro).
        c.MapGet("/offers/received", (int careerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => career.ReceivedOffers
                .Where(o => o.Season == career.Season && career.Players.ContainsKey(o.PlayerId))
                .OrderByDescending(o => o.Id).Select(o => Mapping.Offer(g, career, o)).ToList()));

        c.MapPost("/offers/received/{offerId:int}/accept", (int careerId, int offerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).AcceptReceivedOffer(career, offerId)));

        c.MapPost("/offers/received/{offerId:int}/reject", (int careerId, int offerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).RejectReceivedOffer(career, offerId)));

        // Coaches (seção 8.4).
        c.MapGet("/coaches", (int careerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career =>
            {
                var svc = g.ServiceFor(career);
                var current = career.HumanTeam.Coach;
                return new CoachMarketDto(current is null ? null : Mapping.Coach(current),
                    svc.CoachMarket(career).Select((k, i) => new CoachOfferDto(i, Mapping.Coach(k), svc.CoachHireCost(career, k))).ToList());
            }));

        c.MapPost("/coaches/{index:int}/hire", (int careerId, int index, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).HireCoach(career, index)));

        // Patrocínio com meta e bônus (seção 8.5).
        c.MapGet("/sponsors", (int careerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => new SponsorsDto(
                career.Sponsor?.Season == career.Season ? Mapping.Sponsor(career.Sponsor) : null,
                career.SponsorOffers.Where(o => o.Season == career.Season).Select(Mapping.Sponsor).ToList(),
                g.ServiceFor(career).SponsorChoicePending(career), g.ContextFor(career).Config.Office.SponsorDeadlineWeek)));

        c.MapPost("/sponsors/{dealId:int}/choose", (int careerId, int dealId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).ChooseSponsor(career, dealId)));

        // Scouting (seção 5.5): relatório do adversário (próximo, ou ?teamId=) e lista de observação.
        c.MapGet("/scouting", (int careerId, int? teamId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career =>
            {
                var (report, message) = g.ServiceFor(career).ScoutReport(career, teamId);
                return new ScoutingDto(report is not null, message, report is null ? null : Mapping.Scout(g, career, report),
                    career.ScoutWatch.Where(career.Players.ContainsKey).Select(id => Mapping.Player(g, career, career.Players[id])).ToList(),
                    g.ContextFor(career).Config.Office.ScoutWatchMax);
            }));

        c.MapPost("/scouting/watch/{playerId:int}", (int careerId, int playerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).Watch(career, playerId, true)));

        c.MapDelete("/scouting/watch/{playerId:int}", (int careerId, int playerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).Watch(career, playerId, false)));

        c.MapPost("/release/{playerId:int}", (int careerId, int playerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).Release(career, playerId)));

        c.MapPut("/training", (int careerId, TrainingRequest req, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career =>
            {
                var plan = new TrainingPlan();
                foreach (var (k, v) in req.Slots)
                {
                    if (!Enum.TryParse<TrainingType>(k, true, out var type)) return CommandResult.Fail($"Treino desconhecido: {k}.");
                    if (v != 0) plan.Slots[type] = v;
                }
                return g.ServiceFor(career).SetTrainingPlan(career, plan);
            }));

        c.MapPut("/lineup", (int careerId, LineupRequest req, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => g.ServiceFor(career).SetLineup(career, req.Starters, req.CaptainId)));

        c.MapPut("/draft-instructions", (int careerId, DraftInstructionsRequest req, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career =>
                Enum.TryParse<DraftInterference>(req.Level, true, out var level) && Enum.TryParse<DraftStyle>(req.Style, true, out var style)
                    ? g.ServiceFor(career).SetDraftInstructions(career, level, req.PriorityBans, style)
                    : CommandResult.Fail("Nível ou estilo inválido.")));

        c.MapPost("/advance", async (int careerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
        {
            if (Owner(http) is not { } owner) return MissingOwner;
            try
            {
                var dto = await s.UseAsync(careerId, owner, career =>
                {
                    var seasonBefore = career.Season;
                    var r = g.ServiceFor(career).AdvanceWeek(career);
                    // Virada de temporada: a carreira adota o meta mais recente (patch novo só aqui, seção 3.5).
                    if (r.Completed && career.Season != seasonBefore) g.ApplyLatestMeta(career);
                    return new AdvanceResultDto(r.Completed, r.AwaitingDraft, r.Season, r.Week, r.Phase,
                        r.FixtureIds.Select(id => career.Fixtures.First(f => f.Id == id))
                            .Where(f => f.TeamA == career.HumanTeamId || f.TeamB == career.HumanTeamId || f.Tournament != TournamentType.Liga)
                            .Select(f => Mapping.Fixture(career, f)).ToList(),
                        r.HumanReportIds, r.NewMessages);
                }, save: true, ct);
                return Results.Ok(dto);
            }
            catch (InvalidOperationException ex) { return Results.BadRequest(new CommandResultDto(false, ex.Message)); }
            catch (KeyNotFoundException ex) { return Results.NotFound(new CommandResultDto(false, ex.Message)); }
        });

        // Draft ao vivo (seção 6.5). O matchId é o id da série em andamento.
        c.MapGet("/draft", (int careerId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) => LiveDraft(http, careerId, null, g, s, ct));
        c.MapGet("/draft/{matchId:int}", (int careerId, int matchId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) => LiveDraft(http, careerId, matchId, g, s, ct));
        c.MapPost("/draft/{matchId:int}/action", (int careerId, int matchId, DraftActionRequest req, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career => career.LiveGame?.FixtureId == matchId
                ? g.ServiceFor(career).LiveDraftAction(career, req.HeroId, req.Slot)
                : CommandResult.Fail("Não há draft ao vivo desta série em andamento.")));

        c.MapGet("/matches", (int careerId, HttpContext http, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => career.MatchReports.OrderByDescending(r => r.Season).ThenByDescending(r => r.Id)
                .Select(r => new { r.Id, r.Season, r.Week, r.Stage, r.GameNumber, Radiant = Mapping.Ref(career, r.RadiantTeamId), Dire = Mapping.Ref(career, r.DireTeamId), r.WinnerTeamId, r.DurationMin })
                .ToList()));

        c.MapGet("/matches/{reportId:int}", (int careerId, int reportId, HttpContext http, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => career.MatchReports.FirstOrDefault(r => r.Id == reportId) is { } r
                ? Mapping.Report(g, career, r) : throw new KeyNotFoundException("Partida não encontrada")));

        c.MapGet("/fixtures", (int careerId, int? week, string? region, bool? mine, HttpContext http, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => career.Fixtures.Where(f => f.Season == career.Season)
                .Where(f => week is null || f.Week == week)
                .Where(f => region is null || f.Region == region)
                .Where(f => mine != true || f.TeamA == career.HumanTeamId || f.TeamB == career.HumanTeamId)
                .OrderBy(f => f.Week).ThenBy(f => f.Id).Select(f => Mapping.Fixture(career, f)).ToList()));

        c.MapGet("/standings", (int careerId, string? region, HttpContext http, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => Competition.Standings(career, region ?? career.HumanTeam.Region)
                .Select((r, i) => new StandingDto(i + 1, Mapping.Ref(career, r.TeamId), r.SeriesWins, r.SeriesLosses, r.GameWins, r.GameLosses,
                    career.CircuitPoints.GetValueOrDefault(r.TeamId))).ToList()));

        c.MapGet("/ti", (int careerId, HttpContext http, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => new TiDto(
                career.Season,
                career.TiTeams.Select(id => Mapping.Ref(career, id)).ToList(),
                Competition.SwissRecords(career).Select(kv => new SwissRecordDto(Mapping.Ref(career, kv.Key), kv.Value.Wins, kv.Value.Losses))
                    .OrderByDescending(x => x.Wins - x.Losses).ToList(),
                career.Fixtures.Where(f => f.Season == career.Season && f.Tournament == TournamentType.TheInternational)
                    .OrderBy(f => f.Id).Select(f => Mapping.Fixture(career, f)).ToList(),
                career.TiPlacement)));

        c.MapGet("/inbox", (int careerId, HttpContext http, ICareerStore s, CancellationToken ct) =>
            Read(http, s, careerId, ct, career => career.Inbox.Select(Mapping.Inbox).Reverse().ToList()));

        c.MapPost("/inbox/read", (int careerId, HttpContext http, ICareerStore s, CancellationToken ct) =>
            Command(http, s, careerId, ct, career =>
            {
                foreach (var m in career.Inbox) m.Read = true;
                return CommandResult.Success();
            }));
    }

    private static async Task<IResult> Read<T>(HttpContext http, ICareerStore store, int id, CancellationToken ct, Func<CareerState, T> map)
    {
        if (Owner(http) is not { } owner) return MissingOwner;
        try { return Results.Ok(await store.UseAsync(id, owner, map, save: false, ct)); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new CommandResultDto(false, ex.Message)); }
    }

    private static async Task<IResult> Command(HttpContext http, ICareerStore store, int id, CancellationToken ct, Func<CareerState, CommandResult> command)
    {
        if (Owner(http) is not { } owner) return MissingOwner;
        try
        {
            var r = await store.UseAsync(id, owner, command, save: true, ct);
            var dto = new CommandResultDto(r.Ok, r.Message);
            return r.Ok ? Results.Ok(dto) : Results.BadRequest(dto);
        }
        catch (KeyNotFoundException ex) { return Results.NotFound(new CommandResultDto(false, ex.Message)); }
    }

    private static async Task<IResult> LiveDraft(HttpContext http, int careerId, int? matchId, GameServices g, ICareerStore store, CancellationToken ct)
    {
        if (Owner(http) is not { } owner) return MissingOwner;
        try
        {
            var dto = await store.UseAsync(careerId, owner, career =>
            {
                if (career.LiveGame is null || (matchId is not null && career.LiveGame.FixtureId != matchId)) return null;
                return Mapping.LiveDraft(g, career, g.ServiceFor(career).LiveDraft(career)!);
            }, save: false, ct);
            return dto is null ? Results.NotFound(new CommandResultDto(false, "Nenhum draft ao vivo em andamento.")) : Results.Ok(dto);
        }
        catch (KeyNotFoundException ex) { return Results.NotFound(new CommandResultDto(false, ex.Message)); }
    }
}
