using DotaManager.Simulation.Draft;

namespace DotaManager.Simulation.Match;

/// <summary>
/// Seção 7.7: em cada disputa, compara a chance real com contrafactuais (sem draft, mesmo nível, sem fadiga,
/// sem compostura, sem ruído) e acumula o quanto cada fator moveu a chance do Radiant.
/// </summary>
public sealed class FactorTracker
{
    /// <summary>Ordem dos contrafactuais calculados em cada disputa.</summary>
    public static readonly MatchFactor[] Counterfactuals =
        [MatchFactor.Draft, MatchFactor.Nivel, MatchFactor.Fadiga, MatchFactor.Compostura, MatchFactor.Sorte];

    private readonly double[] _sum = new double[Enum.GetValues<MatchFactor>().Length];
    private double _weight;

    /// <param name="pRadiant">Chance real do Radiant na disputa.</param>
    /// <param name="withoutFactor">Chance do Radiant sem cada fator, na ordem de <see cref="Counterfactuals"/>.</param>
    public void AddContest(double weight, double pRadiant, ReadOnlySpan<double> withoutFactor)
    {
        if (weight <= 0) return;
        _weight += weight;
        for (var i = 0; i < Counterfactuals.Length; i++)
            _sum[(int)Counterfactuals[i]] += weight * (pRadiant - withoutFactor[i]);
    }

    /// <summary>Duelo de lane: o impacto é o quanto a chance se afastou de 50%.</summary>
    public void AddLane(double weight, double pRadiant)
    {
        if (weight <= 0) return;
        _weight += weight;
        _sum[(int)MatchFactor.Lanes] += weight * (pRadiant - 0.5);
    }

    public FactorReport Report()
    {
        var w = _weight == 0 ? 1 : _weight;
        return new FactorReport(Enum.GetValues<MatchFactor>().ToDictionary(f => f, f => Math.Round(_sum[(int)f] / w * 100, 2)));
    }

    /// <summary>
    /// O fator que mais pesou contra o perdedor. A sorte só é a explicação principal quando pesou mais que o
    /// dobro de qualquer outro fator (pilar 3: aleatoriedade existe, mas não é a desculpa padrão).
    /// </summary>
    public static KeyFactor KeyFactorFor(int loser, FactorReport report, DraftResult draft, MatchContextInfo info)
    {
        var against = Enum.GetValues<MatchFactor>().ToDictionary(f => f, f => report.For(loser, f));
        var nonLuck = against.Where(kv => kv.Key != MatchFactor.Sorte).MinBy(kv => kv.Value);
        var luck = against[MatchFactor.Sorte];
        var (factor, impact) = luck < 2 * nonLuck.Value && luck < 0 ? (MatchFactor.Sorte, luck) : (nonLuck.Key, nonLuck.Value);
        if (impact >= 0) (factor, impact) = (MatchFactor.Sorte, Math.Min(luck, 0)); // nada pesou contra: foi no detalhe

        return new KeyFactor(factor, impact, Sentence(factor, impact, loser, draft, info));
    }

    private static string Sentence(MatchFactor f, double impact, int loser, DraftResult draft, MatchContextInfo info)
    {
        var pct = $"{impact:+0.0;-0.0}% de chance de vitória";
        var winner = 1 - loser;
        switch (f)
        {
            case MatchFactor.Draft:
                var problems = draft.Composition[loser].Problems().ToList();
                if (problems.Count > 0) return $"Fator decisivo: draft. Vocês {problems[0]} ({pct}).";
                return $"Fator decisivo: draft. O draft adversário rendeu mais: {draft.Score[winner]:0} contra {draft.Score[loser]:0} de DraftScore ({pct}).";
            case MatchFactor.Lanes:
                return $"Fator decisivo: fase de lanes. Vocês perderam {info.LanesLost[loser]} de 3 lanes e saíram atrás ({pct}).";
            case MatchFactor.Nivel:
                return $"Fator decisivo: diferença de nível. O adversário executou melhor nas lutas ({pct}).";
            case MatchFactor.Fadiga:
                return $"Fator decisivo: fadiga. O elenco chegou cansado (fadiga média {info.AvgFatigue[loser]:0}) ({pct}).";
            case MatchFactor.Compostura:
                return $"Fator decisivo: compostura. O time sentiu a pressão quando o jogo apertou ({pct}).";
            default:
                return impact < -0.5
                    ? $"Fator decisivo: detalhes. Draft e nível estavam parelhos e as lutas caíram para o outro lado ({pct})."
                    : "Fator decisivo: detalhes. Partida parelha decidida em poucas lutas.";
        }
    }
}

/// <summary>Dados da partida que a frase do fator decisivo usa.</summary>
public sealed record MatchContextInfo(int[] LanesLost, double[] AvgFatigue);
