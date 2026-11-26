using DotaManager.Domain.Draft;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Draft;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;

namespace DotaManager.Tests.Simulation;

[Collection("sim")]
public class DraftEngineTests(SimFixture f)
{
    private DraftTeam Team(string name, double draftIq = 12, DraftGuidelines? g = null, Action<Player>? tweak = null)
    {
        var lineup = Enumerable.Range(1, 5).Select(p => f.Harness.SyntheticPlayer(p, 12)).ToList();
        lineup[4].Attributes[Attribute.DraftIq] = draftIq;
        foreach (var p in lineup) tweak?.Invoke(p);
        return new DraftTeam { Name = name, Lineup = lineup, Guidelines = g ?? new DraftGuidelines() };
    }

    private DraftEngine Engine(DraftTeam a, DraftTeam b, int firstPick = 0) =>
        new(f.Meta, f.Balance.Draft, f.Order, a, b, firstPick);

    [Fact]
    public void DraftCompleto_7Bans5PicksPorTimeSemRepetir()
    {
        var result = Engine(Team("A"), Team("B")).RunToEnd(new SeededRandom(1));
        Assert.Equal(24, result.Log.Count);
        Assert.All(result.Bans, b => Assert.Equal(7, b.Count));
        Assert.All(result.Picks, p => Assert.DoesNotContain(-1, p));
        var all = result.Picks.SelectMany(p => p).Concat(result.Bans.SelectMany(b => b)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void DraftsDeLiga_QuaseNuncaPoemHeroiForaDePosicao()
    {
        var gen = f.Generator();
        int off = 0, total = 0;
        for (var seed = 0; seed < 60; seed++)
        {
            var rng = new SeededRandom(seed);
            var a = DotaManager.Simulation.Calibration.SimHarness.LeagueTeam(gen, rng, "A", null);
            var b = DotaManager.Simulation.Calibration.SimHarness.LeagueTeam(gen, rng, "B", null);
            var r = Engine(DotaManager.Simulation.Calibration.SimHarness.ToDraftTeam(a), DotaManager.Simulation.Calibration.SimHarness.ToDraftTeam(b), seed % 2)
                .RunToEnd(rng);
            for (var side = 0; side < 2; side++)
            for (var slot = 0; slot < 5; slot++)
            {
                total++;
                if (!f.Meta.IsViable(r.Picks[side][slot], slot + 1)) off++;
            }
        }
        Assert.True(off / (double)total < 0.03, $"{off} de {total} picks fora de posição");
    }

    [Fact]
    public void PrimeiroPassoEhBanDoTimeDoFirstPick()
    {
        var engine = Engine(Team("A"), Team("B"), firstPick: 1);
        Assert.Equal(1, engine.CurrentSide);
        Assert.False(engine.CurrentStep.IsPick);
        var first = engine.RunToEnd(new SeededRandom(2)).Log.First(a => a.IsPick);
        Assert.Equal(1, first.Side);
    }

    [Fact]
    public void DraftIq20_EhDeterministicoEPegaOMelhor()
    {
        var a = Team("A", draftIq: 20);
        var b = Team("B", draftIq: 20);
        var r1 = Engine(a, b).RunToEnd(new SeededRandom(1));
        var r2 = Engine(a, b).RunToEnd(new SeededRandom(999));
        Assert.Equal(r1.Log.Select(x => x.HeroIndex), r2.Log.Select(x => x.HeroIndex));
    }

    [Fact]
    public void Teimoso_SoJogaHeroisDoPool()
    {
        var a = Team("A", tweak: p => p.Traits.Add(Trait.Teimoso));
        for (var seed = 0; seed < 10; seed++)
        {
            var r = Engine(a, Team("B")).RunToEnd(new SeededRandom(seed));
            for (var slot = 0; slot < 5; slot++)
                Assert.True(a.Lineup[slot].InPool(f.Meta.HeroIds[r.Picks[0][slot]]));
        }
    }

    [Fact]
    public void Teimoso_SemHeroiDoPoolDisponivel_EhForcadoForaDoPool()
    {
        // Pool de um herói só, banido no primeiro passo: o draft não pode travar.
        var a = Team("A", tweak: p =>
        {
            p.Traits.Add(Trait.Teimoso);
            p.HeroPool = [p.HeroPool[0]];
        });
        var engine = Engine(a, Team("B"));
        engine.Apply(f.Meta.IndexOf(a.Lineup[0].HeroPool[0].HeroId), -1);
        var r = engine.RunToEnd(new SeededRandom(3));
        Assert.DoesNotContain(-1, r.Picks[0]);
    }

    [Fact]
    public void Diretrizes_BanPrioritarioNoTop5EhRespeitado()
    {
        var probe = Engine(Team("A"), Team("B"));
        var fifth = probe.Suggest(0, 5)[4];
        var heroId = f.Meta.HeroIds[fifth.HeroIndex];
        var guided = Team("A", g: new DraftGuidelines { Level = DraftInterference.Diretrizes, PriorityBans = [heroId] });
        var action = Engine(guided, Team("B")).AiAct(new SeededRandom(1));
        Assert.Equal(fifth.HeroIndex, action.HeroIndex);

        // Em "Livre" o capitão ignora a lista.
        var free = Team("A", draftIq: 20, g: new DraftGuidelines { Level = DraftInterference.Livre, PriorityBans = [heroId] });
        Assert.NotEqual(fifth.HeroIndex, Engine(free, Team("B")).AiAct(new SeededRandom(1)).HeroIndex);
    }

    [Fact]
    public void Sugestoes_TresComMotivo()
    {
        var engine = Engine(Team("A"), Team("B"));
        while (!engine.CurrentStep.IsPick) engine.AiAct(new SeededRandom(1));
        var s = engine.Suggest(engine.CurrentSide);
        Assert.Equal(3, s.Count);
        Assert.All(s, c => Assert.False(string.IsNullOrWhiteSpace(c.Reason)));
        Assert.True(s[0].Score >= s[1].Score && s[1].Score >= s[2].Score);
    }

    [Fact]
    public void AoVivo_AplicaPickERecusaHeroiIndisponivel()
    {
        var engine = Engine(Team("A"), Team("B"));
        var banned = engine.Apply(0, -1).HeroIndex;
        Assert.False(engine.IsAvailable(banned));
        Assert.Throws<InvalidOperationException>(() => engine.Apply(banned, -1));
    }

    [Fact]
    public void Composicao_SemIniciadorPerdePontos()
    {
        var engine = Engine(Team("A"), Team("B"));
        var noInitiator = Enumerable.Range(0, f.Meta.Count)
            .Where(h => !f.Meta.Has(h, DotaManager.Simulation.Meta.HeroRoles.Initiator)).Take(5).ToArray();
        var report = engine.Composition(noInitiator);
        Assert.False(report.HasInitiator);
        Assert.Contains("ficou sem iniciador", report.Problems());
        Assert.True(engine.CompositionScore(noInitiator) <= f.Balance.Draft.NoInitiatorPenalty);
    }
}
