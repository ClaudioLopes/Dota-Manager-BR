using System.Security.Cryptography;
using System.Text;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Meta;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;

namespace DotaManager.Simulation.Players;

/// <summary>Opções de uma geração. <see cref="QualityShift"/> desloca as faixas (força da região/divisão).</summary>
public sealed record GenerationOptions
{
    public int? Position { get; init; }
    public string Region { get; init; } = "WEU";
    public double QualityShift { get; init; }
    public string? ArchetypeId { get; init; }
}

/// <summary>Gera jogadores fictícios a partir dos arquétipos (DESIGN.md 4.4).</summary>
public sealed class PlayerGenerator(
    MetaContext meta,
    ArchetypeFile archetypes,
    NameData names,
    IReadOnlySet<string> reservedNickHashes)
{
    public const int MinPool = 6, MaxPool = 15;
    private readonly HashSet<string> _usedNicks = new(StringComparer.OrdinalIgnoreCase);
    private int _nextId = 1;

    public Player Generate(IRandomSource rng, GenerationOptions? options = null)
    {
        options ??= new GenerationOptions();
        var archetype = PickArchetype(rng, options);
        var position = options.Position
                       ?? (archetype.Positions.Length > 0 ? archetype.Positions[rng.Next(0, archetype.Positions.Length)] : rng.Next(1, 6));

        var attrs = new PlayerAttributes();
        foreach (var a in PlayerAttributes.All)
        {
            var r = archetype.RangeFor(a);
            attrs[a] = Uniform(rng, r.Min, r.Max) + options.QualityShift;
        }

        var age = rng.Next(archetype.AgeMin, archetype.AgeMax + 1);
        var avg = attrs.Average([.. PlayerAttributes.All]);
        var potential = Math.Clamp(Math.Max(Uniform(rng, archetype.Potential.Min, archetype.Potential.Max) + options.QualityShift, avg + 0.5), 1, 20);

        var region = names.Regions.TryGetValue(options.Region, out var rn) ? rn : names.Regions.Values.First();
        return new Player
        {
            Id = _nextId++,
            Nick = NewNick(rng),
            RealName = $"{Pick(rng, region.FirstNames)} {Pick(rng, region.LastNames)}",
            Nationality = Pick(rng, region.Nationalities),
            Age = age,
            Position = position,
            Archetype = archetype.Id,
            Attributes = attrs,
            Potential = Math.Round(potential, 1),
            Morale = 70,
            Traits = PickTraits(rng, archetype),
            HeroPool = BuildPool(rng, position, archetype),
        };
    }

    private Archetype PickArchetype(IRandomSource rng, GenerationOptions options)
    {
        if (options.ArchetypeId is { } id)
            return archetypes.Archetypes.Find(a => a.Id == id) ?? throw new ArgumentException($"Arquétipo {id} não existe");
        var candidates = archetypes.Archetypes
            .Where(a => options.Position is null || a.Positions.Length == 0 || a.Positions.Contains(options.Position.Value))
            .ToList();
        return WeightedPick(rng, candidates, a => a.Weight);
    }

    private static List<Trait> PickTraits(IRandomSource rng, Archetype archetype)
    {
        var pool = archetype.Traits
            .Select(kv => (Trait: Enum.Parse<Trait>(kv.Key, ignoreCase: true), Weight: kv.Value))
            .ToList();
        foreach (var t in Enum.GetValues<Trait>())
            if (!pool.Exists(p => p.Trait == t)) pool.Add((t, 0.3));

        var result = new List<Trait>();
        while (result.Count < 2)
        {
            var left = pool.Where(p => !result.Contains(p.Trait)).ToList();
            var t = WeightedPick(rng, left, p => p.Weight).Trait;
            // Ego alto e Mentor no mesmo jogador fica estranho; Profissional e Tilter também.
            if ((t == Trait.Mentor && result.Contains(Trait.EgoAlto)) || (t == Trait.EgoAlto && result.Contains(Trait.Mentor))) continue;
            result.Add(t);
        }
        return result;
    }

    /// <summary>6 a 15 heróis viáveis na posição, puxados para os roles e a curva do arquétipo (seção 4.2).</summary>
    private List<PlayerHero> BuildPool(IRandomSource rng, int position, Archetype archetype)
    {
        var preferred = MetaContext.ParseRoles(archetype.PreferredRoles);
        var candidates = new List<(int Hero, double Weight)>();
        for (var h = 0; h < meta.Count; h++)
        {
            if (!meta.IsViable(h, position)) continue;
            var w = meta.Positions[h, position - 1] + 0.2;
            if (preferred != HeroRoles.None && (meta.Roles[h] & preferred) != 0) w *= 1.8;
            if (archetype.CurvePreference == "late" && meta.Curve[h, 2] >= 1.05) w *= 1.6;
            if (archetype.CurvePreference == "early" && meta.Curve[h, 0] >= 1.05) w *= 1.6;
            candidates.Add((h, w));
        }

        var size = Math.Min(candidates.Count, rng.Next(MinPool, MaxPool + 1));
        var chosen = new List<int>();
        while (chosen.Count < size)
        {
            var pick = WeightedPick(rng, candidates, c => c.Weight);
            chosen.Add(pick.Hero);
            candidates.Remove(pick);
        }

        var pool = chosen
            .Select(h => new PlayerHero { HeroId = meta.HeroIds[h], Mastery = Math.Round(Uniform(rng, 40, 90)) })
            .OrderByDescending(p => p.Mastery)
            .ToList();
        if (pool.Count > 0)
        {
            pool[0].IsSignature = true;
            pool[0].Mastery = Math.Max(pool[0].Mastery, Math.Round(Uniform(rng, 85, 98)));
        }
        return pool;
    }

    private string NewNick(IRandomSource rng)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var word = Pick(rng, names.NickWords);
            var nick = Pick(rng, names.NickPrefixes) + word + Pick(rng, names.NickSuffixes);
            if (rng.NextDouble() < 0.3) nick = nick.ToLowerInvariant();
            if (nick.Length < 3 || _usedNicks.Contains(nick) || reservedNickHashes.Contains(NickHash(nick))) continue;
            _usedNicks.Add(nick);
            return nick;
        }
        // Espaço de nomes esgotado: sufixo numérico garante unicidade.
        var fallback = Pick(rng, names.NickWords) + rng.Next(100, 999);
        _usedNicks.Add(fallback);
        return fallback;
    }

    /// <summary>Hash do nick normalizado (minúsculas, só letras e números). Igual ao usado em reserved-nicks.json.</summary>
    public static string NickHash(string nick)
    {
        var normalized = new string(nick.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16].ToLowerInvariant();
    }

    private static double Uniform(IRandomSource rng, double min, double max) => min + (max - min) * rng.NextDouble();

    private static string Pick(IRandomSource rng, string[] items) => items.Length == 0 ? "" : items[rng.Next(0, items.Length)];

    internal static T WeightedPick<T>(IRandomSource rng, IReadOnlyList<T> items, Func<T, double> weight)
    {
        var total = items.Sum(weight);
        var u = rng.NextDouble() * total;
        foreach (var item in items)
        {
            u -= weight(item);
            if (u <= 0) return item;
        }
        return items[^1];
    }
}
