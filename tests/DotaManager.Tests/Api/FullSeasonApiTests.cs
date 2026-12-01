using System.Net;
using System.Net.Http.Json;
using DotaManager.Contracts;
using DotaManager.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DotaManager.Tests.Api;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"dotamanager-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={DbPath}");
        builder.UseSetting("Meta:SyncEnabled", "false");
        builder.UseSetting("Data:Path", Path.Combine(TestPaths.RepoRoot, "data"));
        builder.UseEnvironment("Testing");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(DbPath); } catch (IOException) { }
    }
}

/// <summary>
/// Critério de saída da Fase 4 (DESIGN.md 10.1): uma temporada inteira jogável até a final do TI, só pela API
/// que o navegador usa, incluindo draft ao vivo, treino, escalação, mercado e relatório da partida.
/// </summary>
public class FullSeasonApiTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _http;
    private readonly ApiFactory _factory;

    public FullSeasonApiTests(ApiFactory factory)
    {
        _factory = factory;
        _http = Client(Guid.NewGuid().ToString("N"));
    }

    private HttpClient Client(string ownerKey)
    {
        var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Owner-Key", ownerKey);
        return http;
    }

    private async Task<T> Get<T>(string url) =>
        (await _http.GetFromJsonAsync<T>(url)) ?? throw new InvalidOperationException($"GET {url} vazio");

    private async Task<CommandResultDto> Send(HttpMethod method, string url, object body)
    {
        var r = await _http.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) });
        return (await r.Content.ReadFromJsonAsync<CommandResultDto>())!;
    }

    [Fact]
    public async Task TemporadaInteira_PeloNavegador_AteAFinalDoTI()
    {
        var created = await (await _http.PostAsJsonAsync("/api/careers", new NewCareerRequest("SA", "Time do Teste", "TDT", "Normal", 11)))
            .Content.ReadFromJsonAsync<CareerSummaryDto>();
        var id = created!.Id;
        var root = $"/api/careers/{id}";

        // Gestão antes da primeira semana: treino, escalação, mercado, draft ao vivo.
        var team = await Get<TeamDto>($"{root}/team");
        Assert.Equal("Time do Teste", team.Team.Name);
        Assert.True((await Send(HttpMethod.Put, $"{root}/training", new TrainingRequest(new Dictionary<string, int>
            { ["LastHitMecanica"] = 2, ["ReplayReview"] = 2, ["TeamfightDrills"] = 2, ["PoolDeHeroi"] = 1, ["Descanso"] = 2, ["Scouting"] = 1 }))).Ok);
        Assert.False((await Send(HttpMethod.Put, $"{root}/training", new TrainingRequest(new Dictionary<string, int> { ["Descanso"] = 3 }))).Ok);
        Assert.True((await Send(HttpMethod.Put, $"{root}/lineup", new LineupRequest(team.Starters, team.Starters[4]))).Ok);

        var market = await Get<List<PlayerDto>>($"{root}/players?free=true&position=5");
        Assert.NotEmpty(market);
        Assert.All(market, p => Assert.Null(p.Team));
        var cheap = market.OrderBy(p => p.SalaryDemand).First();
        var offer = await Send(HttpMethod.Post, $"{root}/offers", new OfferRequest(cheap.Id, cheap.SalaryDemand * 1.2, 1, "Reserva", 0));
        Assert.True(offer.Ok || offer.Message.Contains("Ego"), offer.Message);

        Assert.True((await Send(HttpMethod.Put, $"{root}/draft-instructions", new DraftInstructionsRequest("AoVivo", [], "Nenhum"))).Ok);

        var liveGames = 0;
        var watchedOnly = 0;
        var weeks = 0;
        while (true)
        {
            var r = await (await _http.PostAsync($"{root}/advance", null)).Content.ReadFromJsonAsync<AdvanceResultDto>();
            Assert.NotNull(r);
            if (r.AwaitingDraft)
            {
                // Com draft "Ao vivo" o manager faz o draft; senão os capitães já fizeram e só a partida está ao vivo.
                var conducting = !(await _http.GetAsync($"{root}/match/live")).IsSuccessStatusCode;
                if (!conducting) watchedOnly++;
                // O manager faz o draft: segue a 1ª sugestão da IA nos picks e bane o herói disponível mais forte.
                while (conducting)
                {
                    var d = await Get<LiveDraftDto>($"{root}/draft");
                    Assert.Equal(d.HumanSide, d.CurrentSide);
                    Assert.Equal(d.FixtureId, (await Get<LiveDraftDto>($"{root}/draft/{d.FixtureId}")).FixtureId);
                    var (hero, slot) = d.CurrentAction == "pick"
                        ? (d.Suggestions[0].HeroId, d.Suggestions[0].Slot)
                        : (d.Heroes.First(h => h.Available).HeroId, -1);
                    Assert.Equal(3, d.CurrentAction == "pick" ? d.Suggestions.Count : 3);
                    var a = await Send(HttpMethod.Post, $"{root}/draft/{d.FixtureId}/action", new DraftActionRequest(hero, slot));
                    Assert.True(a.Ok, a.Message);
                    if (a.Message.StartsWith("Draft concluído")) { liveGames++; break; }
                }
                // Partida ao vivo: revela aos poucos, faz uma chamada tática no 1º jogo e vai até o fim.
                var live = await Get<LiveMatchDto>($"{root}/match/live");
                Assert.Equal(0, live.Revealed);
                Assert.Equal(3, live.CallsLeft);
                Assert.True((await Send(HttpMethod.Post, $"{root}/match/live/advance", new LiveAdvanceRequest(16))).Ok);
                live = await Get<LiveMatchDto>($"{root}/match/live");
                Assert.All(live.Events, e => Assert.True(e.Minute <= live.Revealed));
                if (liveGames == 1 && live.Revealed >= 15)
                {
                    var call = await Send(HttpMethod.Post, $"{root}/match/live/stance", new StanceRequest("Lutar", 15));
                    Assert.True(call.Ok, call.Message);
                    Assert.Equal("Lutar", (await Get<LiveMatchDto>($"{root}/match/live")).Stance);
                }
                var end = await Send(HttpMethod.Post, $"{root}/match/live/finish", new { });
                Assert.True(end.Ok, end.Message);
                Assert.StartsWith("Partida concluída", end.Message);
                continue; // a mesma semana continua
            }
            Assert.True(r.Completed);
            weeks++;
            if (weeks == 4)
                Assert.True((await Send(HttpMethod.Put, $"{root}/draft-instructions", new DraftInstructionsRequest("Diretrizes", [], "Luta"))).Ok);
            // Desligar o "ver ao vivo": o resto da temporada corre sem parar.
            if (weeks == 9)
            {
                Assert.True(watchedOnly >= 1, "nenhum jogo só com a partida ao vivo");
                Assert.True((await Get<DashboardDto>($"{root}/dashboard")).WatchLive);
                Assert.True((await Send(HttpMethod.Put, $"{root}/watch-live", new WatchLiveRequest(false))).Ok);
                Assert.False((await Get<DashboardDto>($"{root}/dashboard")).WatchLive);
            }
            if (weeks == 6)
            {
                // O job de sync grava um patch novo no meio da temporada: a carreira não pode mudar de meta agora.
                using var scope = _factory.Services.CreateScope();
                var metaStore = scope.ServiceProvider.GetRequiredService<DotaManager.Application.Meta.IMetaSnapshotStore>();
                var next = DotaManager.Meta.Calculation.SnapshotBlender.Clone((await metaStore.GetLatestAsync())!);
                next.Patch = "7.43";
                foreach (var h in next.Heroes.Take(10)) h.HeroPower = Math.Min(90, h.HeroPower + 15);
                await metaStore.AddAsync(next);
            }
            if (weeks == 8) Assert.Equal("7.42", (await Get<DashboardDto>($"{root}/dashboard")).MetaPatch);
            if (r.Season == 1 && r.Week == 28) break;
            Assert.True(weeks < 40, "temporada não terminou");
        }

        Assert.True(liveGames >= 3, $"só {liveGames} jogos com draft ao vivo");
        var dash = await Get<DashboardDto>($"{root}/dashboard");
        Assert.Equal(2, dash.Season);
        Assert.Equal(1, dash.Week);
        Assert.False(dash.LiveDraftPending);
        // Na virada, a carreira adota o patch novo, com a notícia e a familiaridade de volta a 40.
        Assert.Equal("7.43", dash.MetaPatch);
        Assert.Equal(40, dash.MetaFamiliarity);

        // Relatório pós-jogo de uma partida do time humano.
        var matches = await Get<List<System.Text.Json.JsonElement>>($"{root}/matches");
        Assert.NotEmpty(matches);
        var report = await Get<MatchReportDto>($"{root}/matches/{matches[0].GetProperty("id").GetInt32()}");
        Assert.NotEmpty(report.Events);
        Assert.StartsWith("Fator decisivo", report.KeyFactor);
        Assert.Equal(5, report.Players[0].Count);

        // Assistir ao vivo: o draft na ordem em que aconteceu e o placar a cada evento narrado.
        Assert.NotNull(report.DraftLog);
        Assert.Equal(10, report.DraftLog.Count(x => x.IsPick));
        Assert.Equal(report.DraftLog.Count(x => !x.IsPick), report.Bans[0].Count + report.Bans[1].Count);
        for (var s = 0; s < 2; s++)
            for (var slot = 0; slot < 5; slot++)
                Assert.Equal(report.Players[s][slot].HeroId, report.DraftLog.Single(x => x.IsPick && x.Side == s && x.Slot == slot).HeroId);
        Assert.True(report.Events.Zip(report.Events.Skip(1)).All(p => p.First.Minute <= p.Second.Minute));
        Assert.Contains(report.Events, e => e.KillsR + e.KillsD > 0);
        Assert.All(report.Events, e => Assert.True(e.KillsR <= report.Kills[0] && e.KillsD <= report.Kills[1]));

        // Tabela e TI da temporada que passou já foram para o histórico; a nova tabela começa zerada.
        var standings = await Get<List<StandingDto>>($"{root}/standings");
        Assert.Equal(8, standings.Count);
        // Ranking do circuito: 1ª divisão de todas as regiões, em ordem de pontos.
        var circuit = await Get<List<CircuitRowDto>>($"{root}/circuit");
        Assert.Equal(48, circuit.Count);
        Assert.True(circuit.Zip(circuit.Skip(1)).All(p => p.First.Points >= p.Second.Points));
        Assert.Equal(Enumerable.Range(1, 48), circuit.Select(x => x.Rank));
        var inbox = await Get<List<InboxDto>>($"{root}/inbox");
        Assert.Contains(inbox, m => m.Title.Contains("vence o The International"));
        Assert.Contains(inbox, m => m.Kind == "Patch" && m.Title.StartsWith("Patch 7.43"));

        // Ler uma mensagem marca só ela como lida.
        var unread = inbox.Where(m => !m.Read).ToList();
        Assert.True(unread.Count >= 2);
        Assert.True((await Send(HttpMethod.Post, $"{root}/inbox/{unread[0].Index}/read", new { })).Ok);
        var after = await Get<List<InboxDto>>($"{root}/inbox");
        Assert.True(after.Single(m => m.Index == unread[0].Index).Read);
        Assert.False(after.Single(m => m.Index == unread[1].Index).Read);
        Assert.False((await Send(HttpMethod.Post, $"{root}/inbox/99999/read", new { })).Ok);

        // A carreira salva sobrevive a um recarregamento do banco.
        Assert.Contains(await Get<List<CareerSummaryDto>>("/api/careers"), x => x.Id == id && x.Season == 2);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/careers/9999/dashboard")).StatusCode);
    }

    [Fact]
    public async Task Carreira_SoODonoVeEAltera()
    {
        var owner = Client(Guid.NewGuid().ToString("N"));
        var other = Client(Guid.NewGuid().ToString("N"));
        var created = await (await owner.PostAsJsonAsync("/api/careers", new NewCareerRequest("NA", "Meu Time", null, "Normal", 3)))
            .Content.ReadFromJsonAsync<CareerSummaryDto>();
        Assert.Single((await owner.GetFromJsonAsync<List<CareerSummaryDto>>("/api/careers"))!, c => c.Id == created!.Id);
        Assert.DoesNotContain((await other.GetFromJsonAsync<List<CareerSummaryDto>>("/api/careers"))!, c => c.Id == created!.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/careers/{created!.Id}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/careers/{created.Id}/advance", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _factory.CreateClient().GetAsync("/api/careers")).StatusCode);
        Assert.Equal("MT", (await owner.GetFromJsonAsync<DashboardDto>($"/api/careers/{created.Id}/dashboard"))!.Team.Tag);
    }

    [Fact]
    public async Task HealthCheck_EBackup()
    {
        var health = await _factory.CreateClient().GetFromJsonAsync<System.Text.Json.JsonElement>("/healthz");
        Assert.Equal("ok", health.GetProperty("status").GetString());

        var dir = Path.Combine(Path.GetTempPath(), $"dm-backup-{Guid.NewGuid():N}");
        try
        {
            using var scope = _factory.Services.CreateScope();
            var job = new DotaManager.Infrastructure.Jobs.DatabaseBackupJob(
                _factory.Services.GetRequiredService<IServiceScopeFactory>(), new DotaManager.Infrastructure.Jobs.BackupOptions(dir, Keep: 2),
                TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<DotaManager.Infrastructure.Jobs.DatabaseBackupJob>.Instance);
            var file = await job.RunOnceAsync();
            Assert.True(new FileInfo(file).Length > 100_000);
            // O backup é um banco SQLite válido, com as carreiras dentro.
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT count(*) FROM MetaSnapshots";
                Assert.True(Convert.ToInt32(cmd.ExecuteScalar()) >= 1);
            }
            Assert.Equal(DateTimeOffset.Parse("2026-11-28T04:00:00Z"),
                DotaManager.Infrastructure.Jobs.DatabaseBackupJob.NextRun(DateTimeOffset.Parse("2026-11-27T05:00:00Z")));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Escritorio_PatrocinioCoachScoutingERenovacaoPelaApi()
    {
        var created = await (await _http.PostAsJsonAsync("/api/careers", new NewCareerRequest("EEU", null, null, "Facil", 21)))
            .Content.ReadFromJsonAsync<CareerSummaryDto>();
        var root = $"/api/careers/{created!.Id}";

        var dash = await Get<DashboardDto>($"{root}/dashboard");
        Assert.True(dash.SponsorChoicePending);
        var sponsors = await Get<SponsorsDto>($"{root}/sponsors");
        Assert.Equal(3, sponsors.Offers.Count);
        var balanced = sponsors.Offers.First(o => o.Goal is not null);
        Assert.True((await Send(HttpMethod.Post, $"{root}/sponsors/{balanced.Id}/choose", new { })).Ok);
        dash = await Get<DashboardDto>($"{root}/dashboard");
        Assert.False(dash.SponsorChoicePending);
        Assert.Equal(balanced.Weekly, dash.WeeklySponsor);
        Assert.Equal(balanced.Name, dash.Sponsor);

        var coaches = await Get<CoachMarketDto>($"{root}/coaches");
        Assert.NotNull(coaches.Current);
        var cheapest = coaches.Available[0];
        Assert.True((await Send(HttpMethod.Post, $"{root}/coaches/{cheapest.Index}/hire", new { })).Ok);
        Assert.Equal(cheapest.Coach.Name, (await Get<TeamDto>($"{root}/team")).Coach!.Name);

        // Scouting: sem o slot, só a mensagem; com o slot, relatório do próximo adversário.
        var scouting = await Get<ScoutingDto>($"{root}/scouting");
        Assert.False(scouting.ReportAvailable);
        var free = (await Get<List<PlayerDto>>($"{root}/players?free=true"))[0];
        Assert.True((await Send(HttpMethod.Post, $"{root}/scouting/watch/{free.Id}", new { })).Ok);
        Assert.True((await Send(HttpMethod.Put, $"{root}/training", new TrainingRequest(new Dictionary<string, int>
            { ["LastHitMecanica"] = 3, ["ReplayReview"] = 2, ["TeamfightDrills"] = 2, ["Descanso"] = 2, ["Scouting"] = 1 }))).Ok);
        scouting = await Get<ScoutingDto>($"{root}/scouting");
        Assert.True(scouting.ReportAvailable, scouting.Message);
        Assert.Equal(5, scouting.Report!.Lineup.Count);
        Assert.Contains(scouting.Watchlist, p => p.Id == free.Id && p.Watched);
        Assert.True((await Send(HttpMethod.Delete, $"{root}/scouting/watch/{free.Id}", new { })).Ok);

        // Renovação: contrato que não está no último ano é recusado com o motivo.
        var team = await Get<TeamDto>($"{root}/team");
        var notExpiring = team.Roster.FirstOrDefault(p => !p.CanRenew);
        if (notExpiring is not null)
            Assert.Contains("último ano", (await Send(HttpMethod.Post, $"{root}/renew", new RenewRequest(notExpiring.Id, 50_000, 2, "Titular"))).Message);
        var expiring = team.Roster.FirstOrDefault(p => p.CanRenew && p.RenewMinimum is not null);
        if (expiring is not null)
        {
            var r = await Send(HttpMethod.Post, $"{root}/renew", new RenewRequest(expiring.Id, expiring.RenewMinimum!.Value, 2, expiring.Contract!.Role));
            Assert.True(r.Ok, r.Message);
        }
        Assert.Empty(await Get<List<ReceivedOfferDto>>($"{root}/offers/received"));
    }

    [Fact]
    public async Task Conta_TrazCarreirasDoNavegadorESoOLogadoAcessa()
    {
        var key = Guid.NewGuid().ToString("N");
        var browser = Client(key);
        var created = await (await browser.PostAsJsonAsync("/api/careers", new NewCareerRequest("NA", "Conta Teste", "CTT", "Normal", 3)))
            .Content.ReadFromJsonAsync<CareerSummaryDto>();
        var id = created!.Id;
        Assert.False((await browser.GetFromJsonAsync<AccountDto>("/api/account"))!.LoggedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/api/account/claim", null)).StatusCode);

        var email = $"teste-{Guid.NewGuid():N}@exemplo.test";
        var weak = await browser.PostAsJsonAsync("/api/auth/register", new CredentialsRequest(email, "curta"));
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.True((await browser.PostAsJsonAsync("/api/auth/register", new CredentialsRequest(email, "senha-forte-123"))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/api/auth/login?useCookies=true", new CredentialsRequest(email, "errada-999"))).StatusCode);
        Assert.True((await browser.PostAsJsonAsync("/api/auth/login?useCookies=true", new CredentialsRequest(email, "senha-forte-123"))).IsSuccessStatusCode);
        var me = (await browser.GetFromJsonAsync<AccountDto>("/api/account"))!;
        Assert.True(me.LoggedIn);
        Assert.Equal(email, me.Email);

        // Logado e ainda sem trazer: a conta está vazia.
        Assert.Empty((await browser.GetFromJsonAsync<List<CareerSummaryDto>>("/api/careers"))!);
        var claim = await (await browser.PostAsync("/api/account/claim", null)).Content.ReadFromJsonAsync<CommandResultDto>();
        Assert.Contains("1 carreira", claim!.Message);
        Assert.Contains((await browser.GetFromJsonAsync<List<CareerSummaryDto>>("/api/careers"))!, x => x.Id == id);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"/api/careers/{id}/dashboard")).StatusCode);

        // Outro navegador com a mesma chave, sem login: a carreira não abre mais.
        var thief = Client(key);
        Assert.Equal(HttpStatusCode.NotFound, (await thief.GetAsync($"/api/careers/{id}/dashboard")).StatusCode);

        // Sair: o navegador volta a ser anônimo e não vê a carreira da conta.
        Assert.True((await browser.PostAsync("/api/account/logout", null)).IsSuccessStatusCode);
        Assert.False((await browser.GetFromJsonAsync<AccountDto>("/api/account"))!.LoggedIn);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/api/careers/{id}/dashboard")).StatusCode);

        // De volta à conta, apagar a carreira.
        Assert.True((await browser.PostAsJsonAsync("/api/auth/login?useCookies=true", new CredentialsRequest(email, "senha-forte-123"))).IsSuccessStatusCode);
        Assert.True((await browser.DeleteAsync($"/api/careers/{id}")).IsSuccessStatusCode);
        Assert.Empty((await browser.GetFromJsonAsync<List<CareerSummaryDto>>("/api/careers"))!);
    }

    [Fact]
    public async Task Carreira_IdaEVoltaPeloJson()
    {
        var created = await (await _http.PostAsJsonAsync("/api/careers", new NewCareerRequest("WEU", null, null, "Dificil", 5)))
            .Content.ReadFromJsonAsync<CareerSummaryDto>();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DotaManagerDbContext>();
        var json = db.Careers.Single(r => r.Id == created!.Id).StateJson;
        var back = CareerJson.Deserialize(json);
        Assert.Equal(48, back.Teams.Values.Count(t => t.Division == 1));
        Assert.Equal(8, back.Teams.Values.Count(t => t.Division == 2));
        Assert.Equal(CareerJson.Serialize(back), json);
        var p = back.Players.Values.First();
        Assert.True(p.Attributes.Average([.. DotaManager.Domain.Players.PlayerAttributes.All]) > 1);
        Assert.NotNull(p.Signature);
    }
}
