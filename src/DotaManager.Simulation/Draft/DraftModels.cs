using DotaManager.Domain.Draft;
using DotaManager.Domain.Players;

namespace DotaManager.Simulation.Draft;

/// <summary>Diretrizes do manager (seção 6.2). Em "Livre" o capitão ignora tudo.</summary>
public sealed record DraftGuidelines
{
    public DraftInterference Level { get; init; } = DraftInterference.Livre;
    /// <summary>Até 3 heróis (HeroId) que o manager quer banidos.</summary>
    public IReadOnlyList<int> PriorityBans { get; init; } = [];
    public DraftStyle Style { get; init; } = DraftStyle.Nenhum;
}

/// <summary>Um time no draft. Lineup[i] joga a posição i+1.</summary>
public sealed record DraftTeam
{
    public required string Name { get; init; }
    public required IReadOnlyList<Player> Lineup { get; init; }
    public int CaptainSlot { get; init; } = 4;
    /// <summary>Familiaridade com o meta, 0 a 100 (seção 5.4).</summary>
    public double MetaFamiliarity { get; init; } = 70;
    public DraftGuidelines Guidelines { get; init; } = new();
    /// <summary>Fez scouting do adversário: conhece o herói assinatura dele.</summary>
    public bool HasScouting { get; init; }

    public Player Captain => Lineup[CaptainSlot];
}

public sealed record DraftAction(int Step, int Side, bool IsPick, int HeroIndex, int Slot, bool ByHuman);

/// <summary>Candidato avaliado pela IA, com os componentes do ganho para explicar a sugestão.</summary>
public sealed record DraftCandidate(int HeroIndex, int Slot, double Score)
{
    public double Power { get; init; }
    public double Synergy { get; init; }
    public double Counter { get; init; }
    public double Composition { get; init; }
    public double Prior { get; init; }
    public string Reason { get; init; } = "";
}

/// <summary>O que falta ou sobra numa composição (seção 6.3), usado no draft e na explicação da derrota.</summary>
public sealed record CompositionReport(bool HasInitiator, bool HasDisabler, int NonDamageHeroes, bool SingleDamageType, int OffPosition)
{
    public IEnumerable<string> Problems()
    {
        if (!HasInitiator) yield return "ficou sem iniciador";
        if (!HasDisabler) yield return "ficou sem herói de controle";
        if (NonDamageHeroes >= 3) yield return "ficou com pouco dano";
        if (SingleDamageType) yield return "ficou com um tipo só de dano";
        if (OffPosition > 0) yield return $"jogou {OffPosition} herói(s) fora de posição";
    }
}

public sealed record DraftResult
{
    /// <summary>HeroIndex (do MetaContext) por slot, para cada lado.</summary>
    public required int[][] Picks { get; init; }
    public required IReadOnlyList<int>[] Bans { get; init; }
    public required double[] Score { get; init; }
    public required CompositionReport[] Composition { get; init; }
    public required IReadOnlyList<DraftAction> Log { get; init; }
    /// <summary>Lado (0 ou 1) que fez o first pick.</summary>
    public int FirstPickSide { get; init; }
}
