namespace DotaManager.Contracts;

// DTOs da API (DESIGN.md 9.3), compartilhados entre DotaManager.Api e o front Blazor.

public sealed record CareerSummaryDto(int Id, string Name, string TeamName, string Region, int Season, int Week);

public sealed record RegionDto(string Code, string Name);

public sealed record NewCareerRequest(string Region, string? TeamName, string? TeamTag, string Difficulty = "Normal", int? Seed = null);

public sealed record CommandResultDto(bool Ok, string Message);

public sealed record TeamRefDto(int Id, string Name, string Tag, string Region);

public sealed record GameDto(int WinnerTeamId, double DurationMin, int KillsA, int KillsB, string KeyFactor, int? ReportId);

public sealed record FixtureDto(
    int Id, int Season, int Week, string Tournament, string? Region, string Stage, TeamRefDto TeamA, TeamRefDto TeamB,
    int BestOf, int WinsA, int WinsB, bool Played, int? WinnerTeamId, IReadOnlyList<GameDto> Games);

public sealed record InboxDto(int Index, int Season, int Week, string Kind, string Title, string Body, bool Read);

public sealed record DashboardDto(
    int CareerId, int Season, int Week, string Phase, TeamRefDto Team, double Cash, double WeeklySponsor, double WeeklyPayroll,
    double Prestige, double BoardConfidence, string Goal, bool Fired, bool TransferWindowOpen, bool LiveDraftPending,
    double Teamplay, double MetaFamiliarity, int? LeaguePosition, FixtureDto? NextFixture, IReadOnlyList<FixtureDto> RecentFixtures,
    int UnreadMessages, IReadOnlyList<InboxDto> LatestMessages, string MetaPatch,
    int PendingOffers = 0, bool SponsorChoicePending = false, int ExpiringContracts = 0, string? Sponsor = null, int Division = 1,
    bool LiveMatchPending = false, bool WatchLive = true);

public sealed record HeroPoolDto(int HeroId, string Name, string IconUrl, string Tier, double Mastery, bool Signature);

public sealed record ContractDto(double WeeklySalary, int EndSeason, string Role, string Origin);

public sealed record PlayerDto(
    int Id, string Nick, string RealName, string Nationality, int Age, int Position, string Archetype, double Overall,
    IReadOnlyDictionary<string, int> Attributes, int PotentialMin, int PotentialMax, double Morale, double Fatigue, double Form,
    IReadOnlyList<string> Traits, IReadOnlyList<HeroPoolDto> Heroes, ContractDto? Contract, TeamRefDto? Team,
    double MarketValue, double SalaryDemand, int UnavailableWeeks,
    int ScoutWeeks = 0, bool Watched = false, bool CanRenew = false, double? RenewMinimum = null, bool ForSale = false);

public sealed record CoachDto(string Name, double Quality, double Draft, double PeopleManagement, double WeeklySalary);

public sealed record GuidelinesDto(string Level, IReadOnlyList<int> PriorityBans, string Style);

public sealed record TeamDto(
    TeamRefDto Team, IReadOnlyList<PlayerDto> Roster, int[] Starters, int CaptainId, IReadOnlyDictionary<string, int> Training,
    GuidelinesDto Guidelines, CoachDto? Coach, double Cash, double WeeklySponsor, double WeeklyPayroll, double Teamplay,
    double MetaFamiliarity, int Titles, int Aegis);

public sealed record TrainingRequest(IReadOnlyDictionary<string, int> Slots);

public sealed record LineupRequest(int[] Starters, int CaptainId);

public sealed record DraftInstructionsRequest(string Level, IReadOnlyList<int> PriorityBans, string Style);

public sealed record OfferRequest(int PlayerId, double WeeklySalary, int Seasons, string Role, double TransferFee);

public sealed record AdvanceResultDto(
    bool Completed, bool AwaitingDraft, int Season, int Week, string Phase, IReadOnlyList<FixtureDto> Fixtures,
    IReadOnlyList<int> HumanReportIds, int NewMessages);

public sealed record StandingDto(int Rank, TeamRefDto Team, int SeriesWins, int SeriesLosses, int GameWins, int GameLosses, double CircuitPoints);

public sealed record SwissRecordDto(TeamRefDto Team, int Wins, int Losses);

public sealed record TiDto(
    int Season, IReadOnlyList<TeamRefDto> Qualified, IReadOnlyList<SwissRecordDto> Swiss, IReadOnlyList<FixtureDto> Fixtures,
    IReadOnlyDictionary<int, int> Placements);

public sealed record ReportEventDto(string Clock, string Kind, int Side, string Text, double Minute = 0, int KillsR = 0, int KillsD = 0, double NetWorth = 0);

/// <summary>Partida ao vivo: só os eventos até o minuto revelado (o resto ainda pode mudar com as chamadas).</summary>
public sealed record LiveMatchDto(
    int FixtureId, int GameNumber, int ReportId, string Stage, TeamRefDto Radiant, TeamRefDto Dire, int HumanSide, string SeriesScore,
    double Revealed, double CallsFromMinute, IReadOnlyList<ReportEventDto> Events, IReadOnlyList<LivePickDto>[] Picks,
    string Stance, int CallsLeft, IReadOnlyList<TacticalCallDto> Calls, IReadOnlyList<StanceOptionDto> Stances);

public sealed record LivePickDto(string Nick, string HeroName, string IconUrl);

public sealed record TacticalCallDto(double Minute, string Stance, string Name);

public sealed record StanceOptionDto(string Id, string Name, string Description);

/// <summary>Ranking de pontos de circuito (1ª divisão de todas as regiões) e a situação de cada time quanto ao TI.</summary>
public sealed record CircuitRowDto(int Rank, TeamRefDto Team, double Points, bool Qualified, string Status);

/// <summary>Proposta de emprego para o manager demitido.</summary>
public sealed record JobOfferDto(TeamRefDto Team, int Division, double Prestige, double Cash, double WeeklySponsor, int LeaguePosition,
    string Goal, double Strength);

public sealed record WatchLiveRequest(bool Enabled);

public sealed record LiveAdvanceRequest(double ToMinute);

public sealed record StanceRequest(string Stance, double Minute);

public sealed record DraftLogDto(int Side, bool IsPick, int HeroId, string HeroName, string ImgUrl, string IconUrl, int Slot);

public sealed record ReportPlayerDto(string Nick, int HeroId, string HeroName, string IconUrl, int Kills, int Deaths);

public sealed record MatchReportDto(
    int Id, int FixtureId, int GameNumber, int Season, int Week, string Stage, TeamRefDto Radiant, TeamRefDto Dire,
    int WinnerTeamId, double DurationMin, int[] Kills, IReadOnlyList<ReportPlayerDto>[] Players,
    IReadOnlyList<int>[] Bans, IReadOnlyList<string>[] BanNames, double[] DraftScore, int FirstPickSide, string KeyFactor,
    IReadOnlyDictionary<string, double> Factors, IReadOnlyList<ReportEventDto> Events, IReadOnlyList<DraftLogDto>? DraftLog = null);

public sealed record DraftHeroDto(
    int HeroId, string Name, string ImgUrl, string IconUrl, string Tier, double Power, int[] ViablePositions, bool Available,
    double[] MasteryBySlot);

public sealed record DraftSuggestionDto(int HeroId, string HeroName, int Slot, double Score, string Reason);

public sealed record DraftSlotDto(int Slot, string Nick, int HeroId, string HeroName, string IconUrl);

public sealed record LiveDraftDto(
    int FixtureId, int GameNumber, string Stage, int HumanSide, TeamRefDto Radiant, TeamRefDto Dire, int FirstPickSide,
    int StepIndex, int TotalSteps, int CurrentSide, string CurrentAction, int Phase, bool IsComplete,
    IReadOnlyList<int>[] Bans, IReadOnlyList<DraftSlotDto>[] Picks, IReadOnlyList<DraftSuggestionDto> Suggestions,
    double[] Score, IReadOnlyList<DraftHeroDto> Heroes, string SeriesScore);

public sealed record DraftActionRequest(int HeroId, int Slot);

public sealed record MetaHeroDto(int HeroId, string Name, string ImgUrl, string Tier, double HeroPower, int[] Positions);

public sealed record RenewRequest(int PlayerId, double WeeklySalary, int Seasons, string Role);

public sealed record ReceivedOfferDto(
    int Id, PlayerDto Player, TeamRefDto From, double Fee, double Salary, int Week, int ExpiresWeek, string Status);

public sealed record CoachOfferDto(int Index, CoachDto Coach, double HireCost);

public sealed record CoachMarketDto(CoachDto? Current, IReadOnlyList<CoachOfferDto> Available);

public sealed record SponsorDealDto(int Id, string Name, double Weekly, string? Goal, double Bonus, bool Paid);

public sealed record SponsorsDto(SponsorDealDto? Current, IReadOnlyList<SponsorDealDto> Offers, bool CanChoose, int DeadlineWeek);

public sealed record ScoutHeroDto(int HeroId, string Name, string IconUrl, int Count, int Wins);

public sealed record ScoutReportDto(
    TeamRefDto Team, string Style, double Strength, int SeriesWins, int SeriesLosses, int GamesAnalysed,
    IReadOnlyList<ScoutHeroDto> TopPicks, IReadOnlyList<ScoutHeroDto> TopBans, IReadOnlyList<PlayerDto> Lineup);

public sealed record ScoutingDto(
    bool ReportAvailable, string Message, ScoutReportDto? Report, IReadOnlyList<PlayerDto> Watchlist, int WatchMax);

public sealed record AccountDto(bool LoggedIn, string? Email);

public sealed record TradeQuoteDto(double MinCash, double TheirValue, double MyValueForThem, string? Problem);

public sealed record TradeRequest(int MyPlayerId, int TheirPlayerId, double Cash);

public sealed record CredentialsRequest(string Email, string Password);
