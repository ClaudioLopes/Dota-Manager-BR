using System.Text.Json.Serialization;

namespace DotaManager.Meta.OpenDota;

/// <summary>Resumo de uma partida pro (explorer), com só o necessário para a seção 11.</summary>
public sealed record RealMatchRow
{
    [JsonPropertyName("match_id")] public long MatchId { get; init; }
    [JsonPropertyName("leagueid")] public int LeagueId { get; init; }
    [JsonPropertyName("tier")] public string Tier { get; init; } = "";
    [JsonPropertyName("start_time")] public long StartTime { get; init; }
    [JsonPropertyName("duration")] public int Duration { get; init; }
    [JsonPropertyName("radiant_win")] public bool? RadiantWin { get; init; }
    [JsonPropertyName("radiant_score")] public int? RadiantScore { get; init; }
    [JsonPropertyName("dire_score")] public int? DireScore { get; init; }
    [JsonPropertyName("radiant_team_id")] public long? RadiantTeamId { get; init; }
    [JsonPropertyName("dire_team_id")] public long? DireTeamId { get; init; }
    /// <summary>radiant_gold_adv no minuto 10 (null se a partida não foi analisada).</summary>
    [JsonPropertyName("gold10")] public int? Gold10 { get; init; }
    [JsonPropertyName("gold20")] public int? Gold20 { get; init; }
    /// <summary>Segundo do primeiro Roshan, a partir de objectives.</summary>
    [JsonPropertyName("first_roshan")] public int? FirstRoshan { get; init; }
}

/// <summary>Linha da tabela picks_bans do explorer. team 0 = Radiant, 1 = Dire.</summary>
public sealed record PickBanRow
{
    [JsonPropertyName("match_id")] public long MatchId { get; init; }
    [JsonPropertyName("ord")] public int Ord { get; init; }
    [JsonPropertyName("is_pick")] public bool IsPick { get; init; }
    [JsonPropertyName("team")] public int Team { get; init; }
    [JsonPropertyName("hero_id")] public int HeroId { get; init; }
}

/// <summary>GET /matches/{id}: só os campos usados na conferência manual.</summary>
public sealed record MatchDetailDto
{
    [JsonPropertyName("match_id")] public long MatchId { get; init; }
    [JsonPropertyName("duration")] public int Duration { get; init; }
    [JsonPropertyName("radiant_win")] public bool RadiantWin { get; init; }
    [JsonPropertyName("radiant_score")] public int RadiantScore { get; init; }
    [JsonPropertyName("dire_score")] public int DireScore { get; init; }
    [JsonPropertyName("radiant_gold_adv")] public List<int>? RadiantGoldAdv { get; init; }
    [JsonPropertyName("objectives")] public List<ObjectiveDto>? Objectives { get; init; }
    [JsonPropertyName("picks_bans")] public List<MatchPickBanDto>? PicksBans { get; init; }
}

public sealed record ObjectiveDto
{
    [JsonPropertyName("time")] public int Time { get; init; }
    [JsonPropertyName("type")] public string Type { get; init; } = "";
}

public sealed record MatchPickBanDto
{
    [JsonPropertyName("is_pick")] public bool IsPick { get; init; }
    [JsonPropertyName("hero_id")] public int HeroId { get; init; }
    [JsonPropertyName("team")] public int Team { get; init; }
    [JsonPropertyName("order")] public int Order { get; init; }
}
