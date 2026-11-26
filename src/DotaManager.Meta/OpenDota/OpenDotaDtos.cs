using System.Text.Json.Serialization;

namespace DotaManager.Meta.OpenDota;

/// <summary>Linha de GET /heroStats (só os campos usados, seção 3).</summary>
public sealed record HeroStatDto
{
    [JsonPropertyName("id")] public int Id { get; init; }
    [JsonPropertyName("localized_name")] public string LocalizedName { get; init; } = "";
    [JsonPropertyName("primary_attr")] public string PrimaryAttr { get; init; } = "";
    [JsonPropertyName("attack_type")] public string AttackType { get; init; } = "";
    [JsonPropertyName("roles")] public List<string> Roles { get; init; } = [];
    [JsonPropertyName("img")] public string Img { get; init; } = "";
    [JsonPropertyName("icon")] public string Icon { get; init; } = "";
    [JsonPropertyName("pro_pick")] public int? ProPick { get; init; }
    [JsonPropertyName("pro_win")] public int? ProWin { get; init; }
    [JsonPropertyName("pro_ban")] public int? ProBan { get; init; }
    [JsonPropertyName("7_pick")] public int? Pick7 { get; init; }
    [JsonPropertyName("7_win")] public int? Win7 { get; init; }
    [JsonPropertyName("8_pick")] public int? Pick8 { get; init; }
    [JsonPropertyName("8_win")] public int? Win8 { get; init; }
}

/// <summary>Linha de GET /heroes/{id}/matchups.</summary>
public sealed record HeroMatchupDto
{
    [JsonPropertyName("hero_id")] public int HeroId { get; init; }
    [JsonPropertyName("games_played")] public int GamesPlayed { get; init; }
    [JsonPropertyName("wins")] public int Wins { get; init; }
}

/// <summary>Linha de GET /constants/patch.</summary>
public sealed record PatchDto
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("date")] public DateTimeOffset Date { get; init; }
    [JsonPropertyName("id")] public int Id { get; init; }
}

public sealed record ExplorerResponse<T>
{
    [JsonPropertyName("rowCount")] public int RowCount { get; init; }
    [JsonPropertyName("rows")] public List<T> Rows { get; init; } = [];
    [JsonPropertyName("err")] public System.Text.Json.JsonElement? Err { get; init; }
}

/// <summary>Uma linha jogador-partida de partida pro, vinda do explorer.</summary>
public sealed record ProPlayerRow
{
    [JsonPropertyName("match_id")] public long MatchId { get; init; }
    [JsonPropertyName("player_slot")] public int PlayerSlot { get; init; }
    [JsonPropertyName("hero_id")] public int HeroId { get; init; }
    [JsonPropertyName("gold_per_min")] public int? GoldPerMin { get; init; }
    [JsonPropertyName("lane_role")] public int? LaneRole { get; init; }
    [JsonPropertyName("radiant_win")] public bool? RadiantWin { get; init; }
    [JsonPropertyName("duration")] public int Duration { get; init; }

    [JsonIgnore] public bool IsRadiant => PlayerSlot < 128;
}

public sealed record CountRow
{
    [JsonPropertyName("n")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long N { get; init; }
}
