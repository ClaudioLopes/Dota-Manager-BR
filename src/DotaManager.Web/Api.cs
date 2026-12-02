using System.Net.Http.Json;
using DotaManager.Contracts;

namespace DotaManager.Web;

/// <summary>Cliente tipado da API (mesma origem: o front é servido pela própria Api).</summary>
public sealed class Api(HttpClient http)
{
    public Task<List<CareerSummaryDto>?> Careers() => http.GetFromJsonAsync<List<CareerSummaryDto>>("api/careers");
    public Task<List<RegionDto>?> Regions() => http.GetFromJsonAsync<List<RegionDto>>("api/regions");
    public Task<List<MetaHeroDto>?> Heroes() => http.GetFromJsonAsync<List<MetaHeroDto>>("api/meta/heroes");

    public async Task<CareerSummaryDto?> Create(NewCareerRequest req)
    {
        var r = await http.PostAsJsonAsync("api/careers", req);
        return r.IsSuccessStatusCode ? await r.Content.ReadFromJsonAsync<CareerSummaryDto>() : null;
    }

    public Task<DashboardDto?> Dashboard(int id) => http.GetFromJsonAsync<DashboardDto>($"api/careers/{id}/dashboard");
    public Task<TeamDto?> Team(int id) => http.GetFromJsonAsync<TeamDto>($"api/careers/{id}/team");
    public Task<TeamDto?> OtherTeam(int id, int teamId) => http.GetFromJsonAsync<TeamDto>($"api/careers/{id}/teams/{teamId}");

    public Task<List<PlayerDto>?> Players(int id, bool free, int? position, string? search) =>
        http.GetFromJsonAsync<List<PlayerDto>>($"api/careers/{id}/players?free={free.ToString().ToLowerInvariant()}" +
            (position is null ? "" : $"&position={position}") + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}"));

    public Task<List<StandingDto>?> Standings(int id, string? region, int division = 1) =>
        http.GetFromJsonAsync<List<StandingDto>>($"api/careers/{id}/standings?division={division}" + (region is null ? "" : $"&region={region}"));

    public Task<List<FixtureDto>?> Fixtures(int id, bool mine, string? region = null) =>
        http.GetFromJsonAsync<List<FixtureDto>>($"api/careers/{id}/fixtures?mine={mine.ToString().ToLowerInvariant()}" + (region is null ? "" : $"&region={region}"));

    public Task<List<CircuitRowDto>?> Circuit(int id) => http.GetFromJsonAsync<List<CircuitRowDto>>($"api/careers/{id}/circuit");
    public Task<TiDto?> Ti(int id) => http.GetFromJsonAsync<TiDto>($"api/careers/{id}/ti");
    public Task<List<InboxDto>?> Inbox(int id) => http.GetFromJsonAsync<List<InboxDto>>($"api/careers/{id}/inbox");
    public Task<MatchReportDto?> Report(int id, int reportId) => http.GetFromJsonAsync<MatchReportDto>($"api/careers/{id}/matches/{reportId}");

    public async Task<LiveDraftDto?> Draft(int id)
    {
        var r = await http.GetAsync($"api/careers/{id}/draft");
        return r.IsSuccessStatusCode ? await r.Content.ReadFromJsonAsync<LiveDraftDto>() : null;
    }

    public async Task<(AdvanceResultDto? Result, string? Error)> Advance(int id)
    {
        var r = await http.PostAsync($"api/careers/{id}/advance", null);
        if (r.IsSuccessStatusCode) return (await r.Content.ReadFromJsonAsync<AdvanceResultDto>(), null);
        var err = await r.Content.ReadFromJsonAsync<CommandResultDto>();
        return (null, err?.Message ?? r.ReasonPhrase);
    }

    public async Task<LiveMatchDto?> LiveMatch(int id)
    {
        var r = await http.GetAsync($"api/careers/{id}/match/live");
        return r.IsSuccessStatusCode ? await r.Content.ReadFromJsonAsync<LiveMatchDto>() : null;
    }

    public Task<CommandResultDto> LiveAdvance(int id, double toMinute) => Send(HttpMethod.Post, $"api/careers/{id}/match/live/advance", new LiveAdvanceRequest(toMinute));
    public Task<CommandResultDto> LiveStance(int id, string stance, double minute) => Send(HttpMethod.Post, $"api/careers/{id}/match/live/stance", new StanceRequest(stance, minute));
    public Task<List<JobOfferDto>?> Jobs(int id) => http.GetFromJsonAsync<List<JobOfferDto>>($"api/careers/{id}/jobs");
    public Task<CommandResultDto> AcceptJob(int id, int teamId) => Send(HttpMethod.Post, $"api/careers/{id}/jobs/{teamId}/accept", new { });
    public Task<CommandResultDto> WatchLive(int id, bool enabled) => Send(HttpMethod.Put, $"api/careers/{id}/watch-live", new WatchLiveRequest(enabled));
    public Task<CommandResultDto> LiveFinish(int id) => Send(HttpMethod.Post, $"api/careers/{id}/match/live/finish", new { });
    public Task<CommandResultDto> DraftAction(int id, int fixtureId, DraftActionRequest req) => Send(HttpMethod.Post, $"api/careers/{id}/draft/{fixtureId}/action", req);
    public Task<CommandResultDto> Training(int id, TrainingRequest req) => Send(HttpMethod.Put, $"api/careers/{id}/training", req);
    public Task<CommandResultDto> Lineup(int id, LineupRequest req) => Send(HttpMethod.Put, $"api/careers/{id}/lineup", req);
    public Task<CommandResultDto> DraftInstructions(int id, DraftInstructionsRequest req) => Send(HttpMethod.Put, $"api/careers/{id}/draft-instructions", req);
    public Task<CommandResultDto> Offer(int id, OfferRequest req) => Send(HttpMethod.Post, $"api/careers/{id}/offers", req);
    public Task<CommandResultDto> Release(int id, int playerId) => Send(HttpMethod.Post, $"api/careers/{id}/release/{playerId}", new { });
    public Task<CommandResultDto> Renew(int id, RenewRequest req) => Send(HttpMethod.Post, $"api/careers/{id}/renew", req);
    public Task<List<ReceivedOfferDto>?> ReceivedOffers(int id) => http.GetFromJsonAsync<List<ReceivedOfferDto>>($"api/careers/{id}/offers/received");
    public Task<CommandResultDto> AnswerOffer(int id, int offerId, bool accept) =>
        Send(HttpMethod.Post, $"api/careers/{id}/offers/received/{offerId}/{(accept ? "accept" : "reject")}", new { });
    public Task<CoachMarketDto?> Coaches(int id) => http.GetFromJsonAsync<CoachMarketDto>($"api/careers/{id}/coaches");
    public Task<CommandResultDto> HireCoach(int id, int index) => Send(HttpMethod.Post, $"api/careers/{id}/coaches/{index}/hire", new { });
    public Task<SponsorsDto?> Sponsors(int id) => http.GetFromJsonAsync<SponsorsDto>($"api/careers/{id}/sponsors");
    public Task<CommandResultDto> ChooseSponsor(int id, int dealId) => Send(HttpMethod.Post, $"api/careers/{id}/sponsors/{dealId}/choose", new { });
    public Task<ScoutingDto?> Scouting(int id, int? teamId = null) =>
        http.GetFromJsonAsync<ScoutingDto>($"api/careers/{id}/scouting" + (teamId is null ? "" : $"?teamId={teamId}"));
    public Task<CommandResultDto> Watch(int id, int playerId, bool watch) =>
        Send(watch ? HttpMethod.Post : HttpMethod.Delete, $"api/careers/{id}/scouting/watch/{playerId}", new { });
    public Task<AccountDto?> Account() => http.GetFromJsonAsync<AccountDto>("api/account");

    /// <summary>Cria a conta. Retorna null se deu certo, ou a mensagem de erro em português.</summary>
    public async Task<string?> Register(string email, string password)
    {
        var r = await http.PostAsJsonAsync("api/auth/register", new CredentialsRequest(email, password));
        if (r.IsSuccessStatusCode) return null;
        try
        {
            var problem = await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            if (problem.TryGetProperty("errors", out var errors))
                return string.Join(" ", errors.EnumerateObject().Select(e => IdentityError(e.Name)).Distinct());
        }
        catch (System.Text.Json.JsonException) { }
        return "Não foi possível criar a conta.";
    }

    private static string IdentityError(string code) => code switch
    {
        "DuplicateUserName" or "DuplicateEmail" => "Já existe uma conta com este e-mail.",
        "InvalidEmail" or "InvalidUserName" => "E-mail inválido.",
        "PasswordTooShort" => "A senha precisa ter pelo menos 8 caracteres.",
        "PasswordRequiresDigit" => "A senha precisa ter pelo menos um número.",
        _ => "Não foi possível criar a conta.",
    };

    public async Task<bool> Login(string email, string password) =>
        (await http.PostAsJsonAsync("api/auth/login?useCookies=true", new CredentialsRequest(email, password))).IsSuccessStatusCode;

    public Task<CommandResultDto> Claim() => Send(HttpMethod.Post, "api/account/claim", new { });
    public Task<CommandResultDto> Logout() => Send(HttpMethod.Post, "api/account/logout", new { });
    public Task<CommandResultDto> DeleteCareer(int id) => Send(HttpMethod.Delete, $"api/careers/{id}", new { });
    public Task<TradeQuoteDto?> TradeQuote(int id, int mine, int theirs) =>
        http.GetFromJsonAsync<TradeQuoteDto>($"api/careers/{id}/trade/quote?mine={mine}&theirs={theirs}");
    public Task<CommandResultDto> Trade(int id, TradeRequest req) => Send(HttpMethod.Post, $"api/careers/{id}/trade", req);
    public Task<CommandResultDto> Sale(int id, int playerId, bool list) =>
        Send(HttpMethod.Post, $"api/careers/{id}/sale/{playerId}?list={list.ToString().ToLowerInvariant()}", new { });
    public Task<CommandResultDto> MarkOneRead(int id, int index) => Send(HttpMethod.Post, $"api/careers/{id}/inbox/{index}/read", new { });
    public Task<CommandResultDto> MarkRead(int id) => Send(HttpMethod.Post, $"api/careers/{id}/inbox/read", new { });

    private async Task<CommandResultDto> Send(HttpMethod method, string url, object body)
    {
        var r = await http.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) });
        try { return await r.Content.ReadFromJsonAsync<CommandResultDto>() ?? new CommandResultDto(r.IsSuccessStatusCode, ""); }
        catch { return new CommandResultDto(false, r.ReasonPhrase ?? "Erro"); }
    }
}

/// <summary>Formatação em PT-BR.</summary>
public static class Fmt
{
    private static readonly System.Globalization.CultureInfo Br = new("pt-BR");
    public static string Money(double v) => (v < 0 ? "−US$ " : "US$ ") + Math.Abs(v).ToString("N0", Br);
    public static string Num(double v, string f = "0.#") => v.ToString(f, Br);
    public static string Clock(double minutes) => $"{(int)minutes}:{(int)((minutes - Math.Floor(minutes)) * 60):00}";
    public static string Pos(int p) => p switch { 1 => "Carry", 2 => "Mid", 3 => "Offlane", 4 => "Suporte 4", 5 => "Suporte 5", _ => "?" };

    public static string Training(string t) => t switch
    {
        "LastHitMecanica" => "Last hit e mecânica", "Laning" => "Laning 1v1", "ReplayReview" => "Replay review",
        "TeamfightDrills" => "Teamfight drills", "PoolDeHeroi" => "Pool de herói", "EstrategiaDraft" => "Estratégia de draft",
        "Descanso" => "Descanso", "Scouting" => "Scouting do adversário", "Scrim" => "Scrim", _ => t,
    };

    public static string Attr(string a) => a switch
    {
        "LastHit" => "Last hit", "Mechanics" => "Mecânica", "Positioning" => "Posicionamento", "Reaction" => "Reação",
        "Laning" => "Laning", "MapReading" => "Leitura de mapa", "DecisionMaking" => "Decisão", "DraftIq" => "Draft IQ",
        "Communication" => "Comunicação", "Leadership" => "Liderança", "Composure" => "Compostura", "Consistency" => "Consistência", _ => a,
    };

    public static string Trait(string t) => t switch
    {
        "EgoAlto" => "Ego alto", "LiderNato" => "Líder nato", "Versatil" => "Versátil", "Mercenario" => "Mercenário", _ => t,
    };

    /// <summary>Classe de cor para atributo de 1 a 20.</summary>
    public static string AttrClass(double v) => v >= 16 ? "a-hi" : v >= 12 ? "a-mid" : v >= 8 ? "a-lo" : "a-bad";

    public static string Stage(string s) => s switch
    {
        _ when s.StartsWith("Liga") => s,
        _ when s.StartsWith("D2 ") => $"Segunda divisão · {s[3..]}",
        "PO-SF1" or "PO-SF2" => "Semifinal regional", "PO-F" => "Final regional",
        "Q-WB1" or "Q-WB2" => "Qualificatório · chave superior", "Q-WBF" => "Qualificatório · final superior",
        "Q-LB1" => "Qualificatório · chave inferior", "Q-LBF" => "Qualificatório · final inferior", "Q-GF" => "Qualificatório · grande final",
        _ when s.StartsWith("TI-Swiss") => $"TI · suíça, rodada {s[^1]}",
        _ when s.StartsWith("TI-WBQF") => "TI · quartas (superior)", "TI-WBSF1" or "TI-WBSF2" => "TI · semifinal superior",
        "TI-LB1a" or "TI-LB1b" => "TI · inferior R1", "TI-LB2a" or "TI-LB2b" => "TI · inferior R2", "TI-WBF" => "TI · final superior",
        "TI-LB3" => "TI · inferior R3", "TI-LBF" => "TI · final inferior", "TI-GF" => "TI · GRANDE FINAL", _ => s,
    };
}
