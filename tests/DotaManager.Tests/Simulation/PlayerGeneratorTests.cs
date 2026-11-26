using DotaManager.Domain.Players;
using DotaManager.Simulation.Players;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;

namespace DotaManager.Tests.Simulation;

[Collection("sim")]
public class PlayerGeneratorTests(SimFixture f)
{
    [Fact]
    public void MesmoSeed_MesmoJogador()
    {
        var a = f.Generator().Generate(new SeededRandom(7));
        var b = f.Generator().Generate(new SeededRandom(7));
        Assert.Equal(a.Nick, b.Nick);
        Assert.Equal(a.Position, b.Position);
        Assert.All(PlayerAttributes.All, attr => Assert.Equal(a.Attributes[attr], b.Attributes[attr]));
    }

    [Fact]
    public void JogadorGerado_RespeitaAsRegrasDaSecao4()
    {
        var gen = f.Generator();
        var rng = new SeededRandom(1);
        for (var i = 0; i < 200; i++)
        {
            var p = gen.Generate(rng, new GenerationOptions { Position = 1 + i % 5 });
            Assert.Equal(1 + i % 5, p.Position);
            Assert.All(PlayerAttributes.All, a => Assert.InRange(p.Attributes[a], 1, 20));
            Assert.InRange(p.Age, 16, 32);
            Assert.InRange(p.HeroPool.Count, PlayerGenerator.MinPool, PlayerGenerator.MaxPool);
            Assert.All(p.HeroPool, h => Assert.True(f.Meta.IsViable(f.Meta.IndexOf(h.HeroId), p.Position)));
            Assert.Single(p.HeroPool, h => h.IsSignature);
            Assert.True(p.Signature!.Mastery >= 85);
            Assert.Equal(2, p.Traits.Distinct().Count());
            Assert.False(string.IsNullOrWhiteSpace(p.RealName));
        }
    }

    [Fact]
    public void Nicks_SaoUnicosENuncaReservados()
    {
        // Reserva todos os nicks sem prefixo/sufixo da lista: o gerador tem de evitar todos.
        var gen = f.Generator(f.Names.NickWords);
        var rng = new SeededRandom(3);
        var nicks = Enumerable.Range(0, 300).Select(_ => gen.Generate(rng).Nick).ToList();
        Assert.Equal(nicks.Count, nicks.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var reserved = f.Names.NickWords.Select(PlayerGenerator.NickHash).ToHashSet();
        Assert.DoesNotContain(nicks, n => reserved.Contains(PlayerGenerator.NickHash(n)));
    }

    [Fact]
    public void NickHash_IgnoraCaixaESimbolos() =>
        Assert.Equal(PlayerGenerator.NickHash("Mir-row"), PlayerGenerator.NickHash("mirrow"));

    [Fact]
    public void Prodigio_TemIdadeEPotencialDoArquetipo()
    {
        var gen = f.Generator();
        var rng = new SeededRandom(9);
        for (var i = 0; i < 50; i++)
        {
            var p = gen.Generate(rng, new GenerationOptions { ArchetypeId = "prodigio" });
            Assert.InRange(p.Age, 16, 18);
            Assert.True(p.Potential >= 16 || p.Potential >= p.Attributes.Average([.. PlayerAttributes.All]));
        }
    }

    [Fact]
    public void Overall_UsaOsPesosDaPosicao()
    {
        var attrs = new PlayerAttributes(10) { [Attribute.LastHit] = 20 };
        // Last hit pesa 0,20 na pos 1 e 0,02 na pos 5.
        Assert.Equal(12.0, f.Weights.Overall(attrs, 1), 6);
        Assert.Equal(10.2, f.Weights.Overall(attrs, 5), 6);
    }
}
