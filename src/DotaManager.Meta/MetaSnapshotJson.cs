using System.Text.Json;
using System.Text.Json.Serialization;
using DotaManager.Domain.Meta;

namespace DotaManager.Meta;

/// <summary>Leitura e escrita do seed-meta.json (modo offline, seção 3.5).</summary>
public static class MetaSnapshotJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Serialize(MetaSnapshot snapshot) => JsonSerializer.Serialize(Round(snapshot), Options);

    public static MetaSnapshot Deserialize(string json) =>
        JsonSerializer.Deserialize<MetaSnapshot>(json, Options) ?? throw new InvalidDataException("seed-meta.json vazio");

    public static async Task<MetaSnapshot> LoadAsync(string path, CancellationToken ct = default) =>
        Deserialize(await File.ReadAllTextAsync(path, ct));

    public static Task SaveAsync(MetaSnapshot snapshot, string path, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return File.WriteAllTextAsync(path, Serialize(snapshot), ct);
    }

    /// <summary>Arredonda para 4 casas para o arquivo ficar legível e com diffs estáveis.</summary>
    private static MetaSnapshot Round(MetaSnapshot s)
    {
        var c = Calculation.SnapshotBlender.Clone(s);
        c.BlendWeight = R(c.BlendWeight);
        foreach (var h in c.Heroes)
        {
            h.WrPro = R(h.WrPro); h.Presence = R(h.Presence); h.WrHigh = R(h.WrHigh); h.MetaScore = R(h.MetaScore);
            h.HeroPower = Math.Round(h.HeroPower, 2);
            h.CurveEarly = R(h.CurveEarly); h.CurveMid = R(h.CurveMid); h.CurveLate = R(h.CurveLate);
            h.PositionDistribution = h.PositionDistribution.Select(R).ToArray();
        }
        foreach (var p in c.Pairs) { p.Counter = R(p.Counter); p.Synergy = R(p.Synergy); }
        return c;

        static double R(double v) => Math.Round(v, 4);
    }
}
