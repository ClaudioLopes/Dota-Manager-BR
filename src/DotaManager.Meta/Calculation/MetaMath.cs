namespace DotaManager.Meta.Calculation;

public static class MetaMath
{
    public static double Logit(double p)
    {
        p = Math.Clamp(p, 1e-6, 1 - 1e-6);
        return Math.Log(p / (1 - p));
    }

    /// <summary>Taxa suavizada (wins + a) / (games + b), usada para encolher amostras pequenas em direção a 50%.</summary>
    public static double Smoothed(int wins, int games, double priorWins, double priorGames) =>
        (wins + priorWins) / (games + priorGames);

    /// <summary>z-score de cada valor em relação à lista. Desvio zero → todos 0.</summary>
    public static double[] ZScores(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return [];
        var mean = values.Average();
        var variance = values.Sum(v => (v - mean) * (v - mean)) / values.Count;
        var sd = Math.Sqrt(variance);
        return sd < 1e-12 ? new double[values.Count] : values.Select(v => (v - mean) / sd).ToArray();
    }
}
