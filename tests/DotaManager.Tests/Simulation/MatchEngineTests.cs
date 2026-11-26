using DotaManager.Domain.Meta;
using DotaManager.Simulation.Calibration;
using DotaManager.Simulation.Draft;
using DotaManager.Simulation.Match;
using DotaManager.Simulation.Random;

namespace DotaManager.Tests.Simulation;

[Collection("sim")]
public class MatchEngineTests(SimFixture f)
{
    private MatchResult Play(int seed, bool narrate = true, double fatigueA = 0, double attrsA = 12)
    {
        var a = f.Harness.SyntheticTeam("Vortex Gaming", attrsA, fatigueA);
        var b = f.Harness.SyntheticTeam("Aurora Five", 12);
        var draft = new DraftEngine(f.Meta, f.Balance.Draft, f.Order, SimHarness.ToDraftTeam(a), SimHarness.ToDraftTeam(b), 0)
            .RunToEnd(new SeededRandom(seed));
        return MatchEngine.Simulate(new MatchSetup { Radiant = a, Dire = b, Draft = draft, Seed = seed, Narrate = narrate }, f.Meta, f.Balance.Match);
    }

    [Fact]
    public void MesmoSeed_MesmaPartida()
    {
        var a = Play(42);
        var b = Play(42);
        Assert.Equal(a.Winner, b.Winner);
        Assert.Equal(a.DurationMin, b.DurationMin);
        Assert.Equal(a.Kills, b.Kills);
        Assert.Equal(a.Events.Select(e => e.Text), b.Events.Select(e => e.Text));
    }

    [Fact]
    public void Narracao_NaoMudaOResultado()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var with = Play(seed, narrate: true);
            var without = Play(seed, narrate: false);
            Assert.Equal(with.Winner, without.Winner);
            Assert.Equal(with.DurationMin, without.DurationMin);
            Assert.Equal(with.Kills, without.Kills);
            Assert.Empty(without.Events);
        }
    }

    [Fact]
    public void Resultado_Coerente()
    {
        for (var seed = 0; seed < 30; seed++)
        {
            var r = Play(seed);
            Assert.InRange(r.Winner, 0, 1);
            Assert.InRange(r.DurationMin, 12, f.Balance.Match.HardCapMinute);
            Assert.Equal(r.Kills[0], r.Players.Where(p => p.Side == 0).Sum(p => p.Kills));
            Assert.Equal(r.Kills[1], r.Players.Where(p => p.Side == 1).Sum(p => p.Kills));
            Assert.Equal(r.Kills[0], r.Players.Where(p => p.Side == 1).Sum(p => p.Deaths));
            Assert.Equal(r.Events.OrderBy(e => e.Minute).Select(e => e.Minute), r.Events.Select(e => e.Minute));
            Assert.Equal(MatchEventKind.Ancient, r.Events[^1].Kind);
            Assert.StartsWith("Fator decisivo", r.KeyFactor.Sentence);
            Assert.Contains(r.Events, e => e.Kind == MatchEventKind.FirstBlood);
        }
    }

    [Fact]
    public void Narracao_FormatoDoDocumento()
    {
        var e = new MatchEvent(23 + 41 / 60.0, MatchEventKind.Smoke, 1, "Smoke da Vortex Gaming pega o Invoker (Mirrow).");
        Assert.Equal("[23:41] Smoke da Vortex Gaming pega o Invoker (Mirrow).", e.ToString());
        foreach (var kind in Enum.GetValues<MatchEventKind>())
            Assert.InRange(Narrator.VariantCount(kind), 5, 10);
    }

    [Fact]
    public void Fadiga_EForca_MudamOResultadoNoAgregado()
    {
        const int n = 300;
        var baseline = Enumerable.Range(0, n).Count(s => Play(1000 + s, narrate: false).Winner == 0);
        var tired = Enumerable.Range(0, n).Count(s => Play(1000 + s, narrate: false, fatigueA: 90).Winner == 0);
        var stronger = Enumerable.Range(0, n).Count(s => Play(1000 + s, narrate: false, attrsA: 15).Winner == 0);
        Assert.True(tired < baseline, $"cansado {tired} vs normal {baseline}");
        Assert.True(stronger > baseline, $"mais forte {stronger} vs normal {baseline}");
    }

    [Fact]
    public void FatorDecisivo_FadigaApareceQuandoOPerdedorEstaExausto()
    {
        var factors = Enumerable.Range(0, 200)
            .Select(s => Play(2000 + s, narrate: false, fatigueA: 100))
            .Where(r => r.Winner == 1)
            .Select(r => r.KeyFactor.Factor)
            .ToList();
        Assert.Contains(MatchFactor.Fadiga, factors);
        Assert.True(factors.Count(x => x == MatchFactor.Fadiga) > factors.Count(x => x == MatchFactor.Sorte));
    }

    [Fact]
    public void Backtest_AtribuiPosicoesPelaDistribuicao()
    {
        // Um time com carry, mid, offlaner e dois suportes óbvios do seed.
        int Best(int pos) => Enumerable.Range(0, f.Meta.Count).OrderByDescending(h => f.Meta.Positions[h, pos - 1]).First();
        var heroes = Enumerable.Range(1, 5).Select(p => f.Meta.HeroIds[Best(p)]).Reverse().ToArray();
        var assigned = Backtest.AssignPositions(f.Meta, heroes)!;
        for (var pos = 1; pos <= 5; pos++)
            Assert.True(f.Meta.Positions[assigned[pos - 1], pos - 1] >= HeroMeta.ViablePositionThreshold);
    }
}
