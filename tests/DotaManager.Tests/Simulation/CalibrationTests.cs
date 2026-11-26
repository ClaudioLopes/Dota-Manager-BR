using DotaManager.Domain.Meta;
using DotaManager.Simulation.Calibration;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Random;

namespace DotaManager.Tests.Simulation;

/// <summary>
/// Versão rápida do SimRunner no CI (seção 7.8): se o motor sair da faixa, o build falha.
/// Usa menos partidas que o SimRunner, então a faixa ganha uma folga de 3 pontos para o erro de amostra.
/// </summary>
[Collection("sim")]
public class CalibrationTests(SimFixture f)
{
    private const int N = 1200;
    private const double Slack = 0.03;

    private double Winrate(Func<int, Matchup> m, int seed) =>
        f.Harness.PlayMany(m, N, seed).Count(x => x.AWon) / (double)N;

    [Fact]
    public void TimesIdenticos_50()
    {
        var a = f.Harness.SyntheticTeam("A", 12);
        var b = f.Harness.SyntheticTeam("B", 12);
        Assert.InRange(Winrate(_ => new Matchup(a, b), 1), 0.48 - Slack, 0.52 + Slack);
    }

    [Fact]
    public void Overall2_Entre62e68()
    {
        var a = f.Harness.SyntheticTeam("A", 14);
        var b = f.Harness.SyntheticTeam("B", 12);
        Assert.InRange(Winrate(_ => new Matchup(a, b), 2), 0.62 - Slack, 0.68 + Slack);
    }

    [Fact]
    public void Overall5_Entre78e85()
    {
        var a = f.Harness.SyntheticTeam("A", 17);
        var b = f.Harness.SyntheticTeam("B", 12);
        Assert.InRange(Winrate(_ => new Matchup(a, b), 3), 0.78 - Slack, 0.85 + Slack);
    }

    [Fact]
    public void DraftSContraC_Entre60e66()
    {
        var a = f.Harness.SyntheticTeam("A", 12);
        var b = f.Harness.SyntheticTeam("B", 12);
        var s = f.Harness.TierPicks(HeroTier.S);
        var c = f.Harness.TierPicks(HeroTier.C);
        Assert.InRange(Winrate(_ => new Matchup(a, b, s, c), 4), 0.60 - Slack, 0.66 + Slack);
    }

    [Fact]
    public void Fadiga80_Entre38e44()
    {
        var a = f.Harness.SyntheticTeam("A", 12, fatigue: 80);
        var b = f.Harness.SyntheticTeam("B", 12);
        Assert.InRange(Winrate(_ => new Matchup(a, b), 5), 0.38 - Slack, 0.44 + Slack);
    }

    [Fact]
    public void MetasReais_DuracaoKillsOuroEViradas()
    {
        var reserved = new HashSet<string>();
        var played = f.Harness.PlayMany(i =>
        {
            var rng = new SeededRandom(77 * 31 + i);
            var gen = new DotaManager.Simulation.Players.PlayerGenerator(f.Meta, f.Archetypes, f.Names, reserved);
            return new Matchup(SimHarness.LeagueTeam(gen, rng, "A", null), SimHarness.LeagueTeam(gen, rng, "B", null));
        }, N, 77);
        var checks = SimStats.From(played).Compare(f.Targets);
        // No CI a amostra é menor: tolerância 1,5× a do arquivo.
        var failed = checks.Where(c => Math.Abs(c.Simulated - c.Real) > c.Tolerance * 1.5).Select(c => $"{c.Name}: sim {c.Simulated:0.###} real {c.Real:0.###}").ToList();
        Assert.True(failed.Count == 0, "Fora da faixa: " + string.Join("; ", failed));
    }

    [Fact]
    public void Balance_ArquivoTemTodosOsCampos()
    {
        var json = File.ReadAllText(TestPaths.Data("balance.json"));
        var fromFile = BalanceConfig.FromJson(json);
        // Gravar e ler de novo não perde nada: o arquivo é a fonte de verdade das constantes.
        Assert.Equal(fromFile.ToJson(), BalanceConfig.FromJson(fromFile.ToJson()).ToJson());
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var matchKeys = doc.RootElement.GetProperty("match").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = typeof(MatchBalance).GetProperties().Select(p => p.Name).Where(n => !matchKeys.Contains(n)).ToList();
        Assert.True(missing.Count == 0, "Faltam em balance.json: " + string.Join(", ", missing));
    }
}
