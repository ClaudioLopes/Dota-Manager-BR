namespace DotaManager.Simulation.Random;

/// <summary>Toda aleatoriedade do motor passa por aqui, sempre com seed explícito.</summary>
public interface IRandomSource
{
    /// <summary>Valor uniforme em [0, 1).</summary>
    double NextDouble();
    /// <summary>Inteiro uniforme em [minInclusive, maxExclusive).</summary>
    int Next(int minInclusive, int maxExclusive);
    /// <summary>Normal com média e desvio dados (Box-Muller).</summary>
    double NextGaussian(double mean = 0, double stdDev = 1);
}

public sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly System.Random _rng = new(seed);

    public int Seed { get; } = seed;

    public double NextDouble() => _rng.NextDouble();

    public int Next(int minInclusive, int maxExclusive) => _rng.Next(minInclusive, maxExclusive);

    public double NextGaussian(double mean = 0, double stdDev = 1)
    {
        var u1 = 1.0 - _rng.NextDouble();
        var u2 = _rng.NextDouble();
        var z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
        return mean + stdDev * z;
    }
}
