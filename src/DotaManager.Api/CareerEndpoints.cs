using DotaManager.Application.Career;
using DotaManager.Contracts;
using DotaManager.Domain.Career;
using DotaManager.Domain.Draft;
using DotaManager.Simulation.Career;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Api;

/// <summary>Endpoints REST da carreira (DESIGN.md 9.3), prefixo /api/careers/{careerId}.</summary>
public static class CareerEndpoints
{
    public static void MapCareerEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/regions", (GameServices g) =>
            g.Ctx.Config.World.Regions.Select(r => new RegionDto(r.Code, r.Name)));

        api.MapGet("/careers", async (ICareerStore store, CancellationToken ct) =>
            (await store.ListAsync(ct)).Select(s => new CareerSummaryDto(s.Id, s.Name, s.TeamName, s.Region, s.Season, s.Week)));

        api.MapPost("/careers", async (NewCareerRequest req, GameServices g, ICareerStore store, CancellationToken ct) =>
        {
            if (!g.Ctx.Config.World.Regions.Any(r => r.Code == req.Region)) return Results.BadRequest(new CommandResultDto(false, "Região inválida."));
            if (!Enum.TryParse<Difficulty>(req.Difficulty, true, out var difficulty)) return Results.BadRequest(new CommandResultDto(false, "Dificuldade inválida."));
            var career = g.Careers.NewCareer(new NewCareerOptions
            {
                Seed = req.Seed ?? Random.Shared.Next(1, int.MaxValue), Difficulty = difficulty, Region = req.Region,
                TeamName = string.IsNullOrWhiteSpace(req.TeamName) ? null : req.TeamName.Trim(),
                TeamTag = string.IsNullOrWhiteSpace(req.TeamTag) ? null : req.TeamTag.Trim().ToUpperInvariant(),
            });
            var id = await store.CreateAsync(career, career.HumanTeam.Name, ct);
            return Results.Ok(new CareerSummaryDto(id, career.HumanTeam.Name, career.HumanTeam.Name, career.HumanTeam.Region, career.Season, career.Week));
        });

        var c = api.MapGroup("/careers/{careerId:int}");

        c.MapGet("/dashboard", (int careerId, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => Mapping.Dashboard(g, career, careerId)));

        c.MapGet("/team", (int careerId, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => Mapping.Team(g, career, career.HumanTeam)));

        c.MapGet("/teams/{teamId:int}", (int careerId, int teamId, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => career.Teams.TryGetValue(teamId, out var t) ? Mapping.Team(g, career, t) : throw new KeyNotFoundException("Time não existe")));

        // Mercado: /players?free=true&position=2&search=nick
        c.MapGet("/players", (int careerId, bool? free, int? position, string? search, int? take, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career =>
            {
                IEnumerable<DotaManager.Domain.Players.Player> q = free == true ? career.FreeAgents : career.Players.Values;
                if (position is >= 1 and <= 5) q = q.Where(p => p.Position == position);
                if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Nick.Contains(search, StringComparison.OrdinalIgnoreCase));
                q = q.Where(p => !career.HumanTeam.Roster.Contains(p.Id));
                return q.OrderByDescending(p => g.Ctx.Overall(p)).Take(Math.Clamp(take ?? 60, 1, 200)).Select(p => Mapping.Player(g, career, p)).ToList();
            }));

        c.MapGet("/players/{playerId:int}", (int careerId, int playerId, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => career.Players.TryGetValue(playerId, out var p) ? Mapping.Player(g, career, p) : throw new KeyNotFoundException("Jogador não existe")));

        c.MapPost("/offers", (int careerId, OfferRequest req, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(s, careerId, ct, career =>
            {
                if (!Enum.TryParse<ContractRole>(req.Role, true, out var role)) return CommandResult.Fail("Papel inválido (Titular ou Reserva).");
                return g.Careers.MakeOffer(career, new Offer(req.PlayerId, req.WeeklySalary, req.Seasons, role, req.TransferFee));
            }));

        c.MapPost("/release/{playerId:int}", (int careerId, int playerId, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(s, careerId, ct, career => g.Careers.Release(career, playerId)));

        c.MapPut("/training", (int careerId, TrainingRequest req, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(s, careerId, ct, career =>
            {
                var plan = new TrainingPlan();
                foreach (var (k, v) in req.Slots)
                {
                    if (!Enum.TryParse<TrainingType>(k, true, out var type)) return CommandResult.Fail($"Treino desconhecido: {k}.");
                    if (v != 0) plan.Slots[type] = v;
                }
                return g.Careers.SetTrainingPlan(career, plan);
            }));

        c.MapPut("/lineup", (int careerId, LineupRequest req, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(s, careerId, ct, career => g.Careers.SetLineup(career, req.Starters, req.CaptainId)));

        c.MapPut("/draft-instructions", (int careerId, DraftInstructionsRequest req, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(s, careerId, ct, career =>
                Enum.TryParse<DraftInterference>(req.Level, true, out var level) && Enum.TryParse<DraftStyle>(req.Style, true, out var style)
                    ? g.Careers.SetDraftInstructions(career, level, req.PriorityBans, style)
                    : CommandResult.Fail("Nível ou estilo inválido.")));

        c.MapPost("/advance", async (int careerId, GameServices g, ICareerStore s, CancellationToken ct) =>
        {
            try
            {
                var dto = await s.UseAsync(careerId, career =>
                {
                    var r = g.Careers.AdvanceWeek(career);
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
        c.MapGet("/draft", (int careerId, GameServices g, ICareerStore s, CancellationToken ct) => LiveDraft(careerId, null, g, s, ct));
        c.MapGet("/draft/{matchId:int}", (int careerId, int matchId, GameServices g, ICareerStore s, CancellationToken ct) => LiveDraft(careerId, matchId, g, s, ct));
        c.MapPost("/draft/{matchId:int}/action", (int careerId, int matchId, DraftActionRequest req, GameServices g, ICareerStore s, CancellationToken ct) =>
            Command(s, careerId, ct, career => career.LiveGame?.FixtureId == matchId
                ? g.Careers.LiveDraftAction(career, req.HeroId, req.Slot)
                : CommandResult.Fail("Não há draft ao vivo desta série em andamento.")));

        c.MapGet("/matches", (int careerId, ICareerStore s, GameServices g, CancellationToken ct) =>
            Read(s, careerId, ct, career => career.MatchReports.OrderByDescending(r => r.Season).ThenByDescending(r => r.Id)
                .Select(r => new { r.Id, r.Season, r.Week, r.Stage, r.GameNumber, Radiant = Mapping.Ref(career, r.RadiantTeamId), Dire = Mapping.Ref(career, r.DireTeamId), r.WinnerTeamId, r.DurationMin })
                .ToList()));

        c.MapGet("/matches/{reportId:int}", (int careerId, int reportId, GameServices g, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => career.MatchReports.FirstOrDefault(r => r.Id == reportId) is { } r
                ? Mapping.Report(g, career, r) : throw new KeyNotFoundException("Partida não encontrada")));

        c.MapGet("/fixtures", (int careerId, int? week, string? region, bool? mine, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => career.Fixtures.Where(f => f.Season == career.Season)
                .Where(f => week is null || f.Week == week)
                .Where(f => region is null || f.Region == region)
                .Where(f => mine != true || f.TeamA == career.HumanTeamId || f.TeamB == career.HumanTeamId)
                .OrderBy(f => f.Week).ThenBy(f => f.Id).Select(f => Mapping.Fixture(career, f)).ToList()));

        c.MapGet("/standings", (int careerId, string? region, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => Competition.Standings(career, region ?? career.HumanTeam.Region)
                .Select((r, i) => new StandingDto(i + 1, Mapping.Ref(career, r.TeamId), r.SeriesWins, r.SeriesLosses, r.GameWins, r.GameLosses,
                    career.CircuitPoints.GetValueOrDefault(r.TeamId))).ToList()));

        c.MapGet("/ti", (int careerId, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => new TiDto(
                career.Season,
                career.TiTeams.Select(id => Mapping.Ref(career, id)).ToList(),
                Competition.SwissRecords(career).Select(kv => new SwissRecordDto(Mapping.Ref(career, kv.Key), kv.Value.Wins, kv.Value.Losses))
                    .OrderByDescending(x => x.Wins - x.Losses).ToList(),
                career.Fixtures.Where(f => f.Season == career.Season && f.Tournament == TournamentType.TheInternational)
                    .OrderBy(f => f.Id).Select(f => Mapping.Fixture(career, f)).ToList(),
                career.TiPlacement)));

        c.MapGet("/inbox", (int careerId, ICareerStore s, CancellationToken ct) =>
            Read(s, careerId, ct, career => career.Inbox.Select(Mapping.Inbox).Reverse().ToList()));

        c.MapPost("/inbox/read", (int careerId, ICareerStore s, CancellationToken ct) =>
            Command(s, careerId, ct, career =>
            {
                foreach (var m in career.Inbox) m.Read = true;
                return CommandResult.Success();
            }));
    }

    private static async Task<IResult> Read<T>(ICareerStore store, int id, CancellationToken ct, Func<CareerState, T> map)
    {
        try { return Results.Ok(await store.UseAsync(id, map, save: false, ct)); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new CommandResultDto(false, ex.Message)); }
    }

    private static async Task<IResult> Command(ICareerStore store, int id, CancellationToken ct, Func<CareerState, CommandResult> command)
    {
        try
        {
            var r = await store.UseAsync(id, command, save: true, ct);
            var dto = new CommandResultDto(r.Ok, r.Message);
            return r.Ok ? Results.Ok(dto) : Results.BadRequest(dto);
        }
        catch (KeyNotFoundException ex) { return Results.NotFound(new CommandResultDto(false, ex.Message)); }
    }

    private static async Task<IResult> LiveDraft(int careerId, int? matchId, GameServices g, ICareerStore store, CancellationToken ct)
    {
        try
        {
            var dto = await store.UseAsync(careerId, career =>
            {
                if (career.LiveGame is null || (matchId is not null && career.LiveGame.FixtureId != matchId)) return null;
                return Mapping.LiveDraft(g, career, g.Careers.LiveDraft(career)!);
            }, save: false, ct);
            return dto is null ? Results.NotFound(new CommandResultDto(false, "Nenhum draft ao vivo em andamento.")) : Results.Ok(dto);
        }
        catch (KeyNotFoundException ex) { return Results.NotFound(new CommandResultDto(false, ex.Message)); }
    }
}
