using System.Text.Json;
using DotaManager.Domain.Players;
using Attribute = DotaManager.Domain.Players.Attribute;

namespace DotaManager.Simulation.Config;

/// <summary>Pesos do overall por posição (data/position-weights.json, seção 4.1).</summary>
public sealed class PositionWeights
{
    private sealed record File(Dictionary<string, Dictionary<string, double>> Positions);

    private readonly double[,] _w = new double[5, 12];

    public double this[int position, Attribute a] => _w[position - 1, (int)a];

    public static PositionWeights FromJson(string json)
    {
        var file = JsonSerializer.Deserialize<File>(json, BalanceConfig.Json)
                   ?? throw new InvalidDataException("position-weights.json vazio");
        var pw = new PositionWeights();
        foreach (var (pos, weights) in file.Positions)
        {
            var p = int.Parse(pos) - 1;
            foreach (var (name, value) in weights)
                pw._w[p, (int)Enum.Parse<Attribute>(name, ignoreCase: true)] = value;
        }
        return pw;
    }

    /// <summary>Overall do jogador numa posição: média ponderada dos atributos.</summary>
    public double Overall(PlayerAttributes attrs, int position)
    {
        double sum = 0, total = 0;
        foreach (var a in PlayerAttributes.All)
        {
            sum += attrs[a] * this[position, a];
            total += this[position, a];
        }
        return total == 0 ? attrs.Average([.. PlayerAttributes.All]) : sum / total;
    }
}

/// <summary>Faixa de valor de um atributo num arquétipo.</summary>
public sealed record AttributeRange(double Min, double Max);

/// <summary>Arquétipo de geração (data/archetypes.json, seção 4.4). Nunca baseado numa pessoa específica.</summary>
public sealed record Archetype
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Posições possíveis (vazio = qualquer).</summary>
    public int[] Positions { get; init; } = [];
    public AttributeRange Default { get; init; } = new(8, 14);
    /// <summary>Faixas específicas por atributo (nome do enum Attribute).</summary>
    public Dictionary<string, AttributeRange> Attributes { get; init; } = [];
    public int AgeMin { get; init; } = 18;
    public int AgeMax { get; init; } = 26;
    public AttributeRange Potential { get; init; } = new(12, 17);
    /// <summary>Roles do OpenDota preferidas no hero pool.</summary>
    public string[] PreferredRoles { get; init; } = [];
    /// <summary>Preferência por curva: "early", "late" ou vazio.</summary>
    public string CurvePreference { get; init; } = "";
    /// <summary>Traços prováveis, com peso relativo.</summary>
    public Dictionary<string, double> Traits { get; init; } = [];
    /// <summary>Peso do arquétipo no sorteio.</summary>
    public double Weight { get; init; } = 1;

    public AttributeRange RangeFor(Attribute a)
    {
        foreach (var (name, range) in Attributes)
            if (string.Equals(name, a.ToString(), StringComparison.OrdinalIgnoreCase)) return range;
        return Default;
    }
}

public sealed record ArchetypeFile(List<Archetype> Archetypes)
{
    public static ArchetypeFile FromJson(string json) =>
        JsonSerializer.Deserialize<ArchetypeFile>(json, BalanceConfig.Json) ?? throw new InvalidDataException("archetypes.json vazio");
}

/// <summary>Nomes civis por região e partes de nick (data/names.json).</summary>
public sealed record NameData
{
    public Dictionary<string, RegionNames> Regions { get; init; } = [];
    public string[] NickWords { get; init; } = [];
    public string[] NickPrefixes { get; init; } = [];
    public string[] NickSuffixes { get; init; } = [];

    public static NameData FromJson(string json) =>
        JsonSerializer.Deserialize<NameData>(json, BalanceConfig.Json) ?? throw new InvalidDataException("names.json vazio");
}

public sealed record RegionNames
{
    public string[] Nationalities { get; init; } = [];
    public string[] FirstNames { get; init; } = [];
    public string[] LastNames { get; init; } = [];
}
