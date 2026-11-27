using DotaManager.Domain.Meta;

namespace DotaManager.Meta.Calculation;

public sealed record HeroChange(int HeroId, string Name, double OldPower, double NewPower, HeroTier OldTier, HeroTier NewTier)
{
    public double Delta => NewPower - OldPower;

    public string Describe() =>
        OldTier == NewTier
            ? $"{Name} {(Delta >= 0 ? "subiu" : "caiu")} {Math.Abs(Delta):0.0} de força (tier {NewTier})"
            : $"{Name} {(Delta >= 0 ? "subiu" : "caiu")} de {OldTier} para {NewTier}";
}

/// <summary>Seção 3.5, item 5: notícia de patch com os 5 heróis que mais subiram e os 5 que mais caíram.</summary>
public sealed record PatchReport(string Patch, IReadOnlyList<HeroChange> Risers, IReadOnlyList<HeroChange> Fallers)
{
    /// <summary>Heróis que não existiam no snapshot anterior.</summary>
    public IReadOnlyList<string> NewHeroes { get; init; } = [];

    /// <summary>Todas as variações (para o impacto no elenco de cada carreira).</summary>
    public IReadOnlyDictionary<int, HeroChange> All { get; init; } = new Dictionary<int, HeroChange>();

    /// <summary>Variação mínima de HeroPower para entrar na notícia.</summary>
    public const double MinDelta = 0.5;

    public static PatchReport Compare(MetaSnapshot previous, MetaSnapshot current, int top = 5)
    {
        var old = previous.Heroes.ToDictionary(h => h.HeroId);
        var changes = current.Heroes
            .Where(h => old.ContainsKey(h.HeroId))
            .Select(h => new HeroChange(h.HeroId, h.Name, old[h.HeroId].HeroPower, h.HeroPower, old[h.HeroId].Tier, h.Tier))
            .ToList();
        return new PatchReport(
            current.Patch,
            changes.Where(c => c.Delta >= MinDelta).OrderByDescending(c => c.Delta).Take(top).ToList(),
            changes.Where(c => c.Delta <= -MinDelta).OrderBy(c => c.Delta).Take(top).ToList())
        {
            NewHeroes = current.Heroes.Where(h => !old.ContainsKey(h.HeroId)).Select(h => h.Name).OrderBy(n => n).ToList(),
            All = changes.ToDictionary(c => c.HeroId),
        };
    }

    /// <summary>
    /// Impacto no elenco: heróis de assinatura ou do top 3 de maestria de cada jogador que mudaram de tier ou
    /// variaram pelo menos <paramref name="minDelta"/> de força.
    /// </summary>
    public IReadOnlyList<string> RosterImpact(IEnumerable<(string Nick, IEnumerable<(int HeroId, bool Signature)> Heroes)> roster, double minDelta = 2)
    {
        var lines = new List<string>();
        foreach (var (nick, heroes) in roster)
            foreach (var (heroId, signature) in heroes)
                if (All.TryGetValue(heroId, out var c) && (c.OldTier != c.NewTier || Math.Abs(c.Delta) >= minDelta))
                    lines.Add($"  {(c.Delta >= 0 ? "+" : "-")} {nick}{(signature ? " (assinatura)" : "")}: {c.Describe()}");
        return lines;
    }

    public string Headline() =>
        Risers.Count > 0 ? $"Patch {Patch}: {Risers[0].Describe()}" : $"Patch {Patch} chegou";

    public string Body()
    {
        var lines = new List<string> { "Em alta:" };
        lines.AddRange(Risers.Select(r => "  + " + r.Describe()));
        lines.Add("Em baixa:");
        lines.AddRange(Fallers.Select(f => "  - " + f.Describe()));
        if (NewHeroes.Count > 0) lines.Add("Heróis novos: " + string.Join(", ", NewHeroes) + ".");
        return string.Join(Environment.NewLine, lines);
    }
}
