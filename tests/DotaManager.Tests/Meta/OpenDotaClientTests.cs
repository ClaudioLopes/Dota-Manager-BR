using System.Net;
using DotaManager.Meta.Calculation;
using DotaManager.Meta.OpenDota;
using Microsoft.Extensions.Options;

namespace DotaManager.Tests.Meta;

/// <summary>Testes com respostas gravadas da API (tests/DotaManager.Tests/Fixtures).</summary>
public class OpenDotaClientTests
{
    private sealed class FixtureHandler(Func<Uri, string> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(respond(request.RequestUri!), System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private static (OpenDotaClient Client, FixtureHandler Handler) Create(Func<Uri, string> respond, string? apiKey = null)
    {
        var handler = new FixtureHandler(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.opendota.com/api/") };
        var opt = Options.Create(new OpenDotaOptions { ApiKey = apiKey, MinInterval = TimeSpan.Zero });
        return (new OpenDotaClient(http, opt, TimeProvider.System), handler);
    }

    private static string Fixture(string name) => File.ReadAllText(TestPaths.Fixture(name));

    [Fact]
    public async Task HeroStatsGravado_ViraTierListCompleta()
    {
        var (client, _) = Create(_ => Fixture("heroStats.json"));
        var stats = await client.GetHeroStatsAsync();
        Assert.True(stats.Count >= 120);
        Assert.Contains(stats, s => s.LocalizedName == "Anti-Mage" && s.Roles.Contains("Carry"));

        var heroes = HeroPowerCalculator.Compute(stats);
        Assert.All(heroes, h => Assert.InRange(h.HeroPower, 20, 90));
        Assert.Contains(heroes, h => h.Tier == DotaManager.Domain.Meta.HeroTier.S);
    }

    [Fact]
    public async Task MatchupsGravado_GeraCounters()
    {
        var (client, handler) = Create(_ => Fixture("matchups-1.json"));
        var matchups = await client.GetMatchupsAsync(1);
        Assert.EndsWith("heroes/1/matchups", handler.Requests[0].AbsolutePath);
        Assert.NotEmpty(matchups);
        var wr = matchups.Select(m => m.HeroId).Append(1).Distinct().ToDictionary(id => id, _ => 0.5);
        var counters = PairCalculator.Counters(new Dictionary<int, IReadOnlyList<HeroMatchupDto>> { [1] = matchups }, wr);
        Assert.All(counters.Values, c => Assert.True(Math.Abs(c) >= PairCalculator.StoreThreshold));
    }

    [Fact]
    public async Task Explorer_LeLinhasEPaginaPorMatchId()
    {
        var (client, handler) = Create(_ => Fixture("explorer-rows.json"));
        var rows = await client.GetProPlayerRowsAsync("7.42", maxMatches: 5);
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.True(r.HeroId > 0));
        var sql = Uri.UnescapeDataString(handler.Requests[0].Query);
        Assert.Contains("mp.patch = '7.42'", sql);
        Assert.Contains("'premium','professional'", sql);
    }

    [Fact]
    public async Task PicksBans_DivideEmLotesDe250Partidas()
    {
        var (client, handler) = Create(_ => """{"rows":[{"match_id":1,"ord":0,"is_pick":false,"team":0,"hero_id":5}],"err":null}""");
        var rows = await client.GetPicksBansAsync(Enumerable.Range(1, 300).Select(i => (long)i).ToList());
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(2, rows.Count);
        Assert.Contains("FROM picks_bans", Uri.UnescapeDataString(handler.Requests[0].Query));
    }

    [Fact]
    public async Task PartidasReais_PaginaAteOMaximo()
    {
        var page = 0;
        var (client, handler) = Create(_ =>
        {
            page++;
            var ids = Enumerable.Range(0, page == 1 ? 500 : 10).Select(i => $$"""{"match_id":{{10_000 - page * 1000 - i}},"duration":2000}""");
            return $$"""{"rows":[{{string.Join(",", ids)}}],"err":null}""";
        });
        var rows = await client.GetRealMatchesAsync("7.41", maxMatches: 1000);
        Assert.Equal(510, rows.Count);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("match_id < 8501", Uri.UnescapeDataString(handler.Requests[1].Query));
    }

    [Fact]
    public async Task ApiKey_VaiNaQueryString()
    {
        var (client, handler) = Create(_ => "[]", apiKey: "abc");
        await client.GetPatchesAsync();
        Assert.Equal("?api_key=abc", handler.Requests[0].Query);
    }

    [Theory]
    [InlineData("40", 1.2)]
    [InlineData("3", 61)]
    [InlineData("-7", 61)]
    public void SaldoDoMinutoBaixo_EsperaAJanelaVirar(string remaining, double expectedSeconds)
    {
        var client = new OpenDotaClient(new HttpClient(), Options.Create(new OpenDotaOptions()), TimeProvider.System);
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.Add("X-Rate-Limit-Remaining-Minute", remaining);
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), client.IntervalAfter(response));
    }

    [Fact]
    public async Task ErroDoExplorer_LancaExcecao()
    {
        var (client, _) = Create(_ => """{"rows":[],"err":"syntax error"}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.CountProMatchesAsync("7.42"));
    }
}
