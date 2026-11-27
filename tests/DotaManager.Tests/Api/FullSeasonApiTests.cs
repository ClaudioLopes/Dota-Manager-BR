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
        _http = factory.CreateClient();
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
        var weeks = 0;
        while (true)
        {
            var r = await (await _http.PostAsync($"{root}/advance", null)).Content.ReadFromJsonAsync<AdvanceResultDto>();
            Assert.NotNull(r);
            if (r.AwaitingDraft)
            {
                // O manager faz o draft: segue a 1ª sugestão da IA nos picks e bane o herói disponível mais forte.
                while (true)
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
                continue; // a mesma semana continua
            }
            Assert.True(r.Completed);
            weeks++;
            if (weeks == 4)
                Assert.True((await Send(HttpMethod.Put, $"{root}/draft-instructions", new DraftInstructionsRequest("Diretrizes", [], "Luta"))).Ok);
            if (r.Season == 1 && r.Week == 28) break;
            Assert.True(weeks < 40, "temporada não terminou");
        }

        Assert.True(liveGames >= 3, $"só {liveGames} jogos com draft ao vivo");
        var dash = await Get<DashboardDto>($"{root}/dashboard");
        Assert.Equal(2, dash.Season);
        Assert.Equal(1, dash.Week);
        Assert.False(dash.LiveDraftPending);

        // Relatório pós-jogo de uma partida do time humano.
        var matches = await Get<List<System.Text.Json.JsonElement>>($"{root}/matches");
        Assert.NotEmpty(matches);
        var report = await Get<MatchReportDto>($"{root}/matches/{matches[0].GetProperty("id").GetInt32()}");
        Assert.NotEmpty(report.Events);
        Assert.StartsWith("Fator decisivo", report.KeyFactor);
        Assert.Equal(5, report.Players[0].Count);

        // Tabela e TI da temporada que passou já foram para o histórico; a nova tabela começa zerada.
        var standings = await Get<List<StandingDto>>($"{root}/standings");
        Assert.Equal(8, standings.Count);
        var inbox = await Get<List<InboxDto>>($"{root}/inbox");
        Assert.Contains(inbox, m => m.Title.Contains("vence o The International"));

        // A carreira salva sobrevive a um recarregamento do banco.
        Assert.Contains(await Get<List<CareerSummaryDto>>("/api/careers"), x => x.Id == id && x.Season == 2);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/careers/9999/dashboard")).StatusCode);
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
        Assert.Equal(48, back.Teams.Count);
        Assert.Equal(CareerJson.Serialize(back), json);
        var p = back.Players.Values.First();
        Assert.True(p.Attributes.Average([.. DotaManager.Domain.Players.PlayerAttributes.All]) > 1);
        Assert.NotNull(p.Signature);
    }
}
