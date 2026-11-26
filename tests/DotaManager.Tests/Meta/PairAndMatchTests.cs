using DotaManager.Domain.Meta;
using DotaManager.Meta.Calculation;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Tests.Meta;

public class PairAndMatchTests
{
    [Fact]
    public void Counter_ComMenosDe15JogosEhZero()
    {
        Assert.Equal(0, PairCalculator.Counter(wins: 14, games: 14, wrA: 0.5, wrB: 0.5));
    }

    [Fact]
    public void Counter_PositivoQuandoAVaiMelhorQueOEsperado()
    {
        // A e B iguais (50%), A venceu 30 de 40: logit(40/60) > 0
        var c = PairCalculator.Counter(30, 40, 0.5, 0.5);
        Assert.Equal(MetaMath.Logit(40.0 / 60.0), c, 6);
        Assert.True(c > 0);
    }

    [Fact]
    public void Counter_DescontaAForcaBase()
    {
        // A já é mais forte: vencer 60% contra B é o esperado, counter perto de zero
        var c = PairCalculator.Counter(wins: 600, games: 1000, wrA: 0.55, wrB: 0.45);
        Assert.InRange(c, -0.05, 0.05);
    }

    [Fact]
    public void Synergy_SomaAForcaEsperada()
    {
        var s = PairCalculator.Synergy(30, 40, 0.5, 0.5);
        Assert.Equal(MetaMath.Logit(40.0 / 60.0), s, 6);
        Assert.Equal(0, PairCalculator.Synergy(5, 10, 0.5, 0.5));
    }

    [Fact]
    public void Merge_GravaSinergiaNasDuasDirecoes()
    {
        var pairs = PairCalculator.Merge(
            new Dictionary<(int, int), double> { [(1, 2)] = 0.2 },
            new Dictionary<(int, int), double> { [(1, 2)] = 0.1 });
        var ab = Assert.Single(pairs, p => p.HeroA == 1 && p.HeroB == 2);
        var ba = Assert.Single(pairs, p => p.HeroA == 2 && p.HeroB == 1);
        Assert.Equal(0.2, ab.Counter);
        Assert.Equal(0.1, ab.Synergy);
        Assert.Equal(0.1, ba.Synergy);
        Assert.Equal(0, ba.Counter);
    }

    [Fact]
    public void SinergiaHeuristica_IniciadorMaisNuker()
    {
        var a = new HeroMeta { Name = "a", Roles = ["Initiator"] };
        var b = new HeroMeta { Name = "b", Roles = ["Nuker"] };
        Assert.Equal(0.03, PairCalculator.HeuristicSynergy(a, b), 6);
    }

    private static List<ProPlayerRow> Match(long id, bool radiantWin, int duration, int[] heroes, int[] gpm, int[] lanes) =>
        Enumerable.Range(0, 10).Select(i => new ProPlayerRow
        {
            MatchId = id, PlayerSlot = i < 5 ? i : 128 + i - 5, HeroId = heroes[i], GoldPerMin = gpm[i],
            LaneRole = lanes[i], RadiantWin = radiantWin, Duration = duration,
        }).ToList();

    [Fact]
    public void Posicoes_PelaLaneEPeloGpmDentroDaLane()
    {
        var rows = Match(1, true, 2000,
            heroes: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
            gpm: [300, 650, 500, 250, 400, 700, 600, 450, 300, 200],
            lanes: [1, 1, 2, 3, 3, 1, 2, 3, 3, 1]);
        var radiant = ProMatchAnalyzer.Teams(rows).Single(t => t.Radiant);
        var pos = ProMatchAnalyzer.AssignPositions(radiant.Players)!;
        Assert.Equal(2, pos[2]); // herói 3 jogou o meio
        Assert.Equal(1, pos[1]); // safe lane, 650
        Assert.Equal(5, pos[0]); // safe lane, 300
        Assert.Equal(3, pos[4]); // off lane, 400
        Assert.Equal(4, pos[3]); // off lane, 250
    }

    [Fact]
    public void Posicoes_OfflanerQueFarmaMaisQueOCarryContinuaPos3()
    {
        // Carry da safe com 450 de GPM, offlaner com 600: pelo ranking só de GPM, o offlaner viraria pos 1.
        var rows = Match(1, false, 2000,
            heroes: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
            gpm: [450, 250, 550, 600, 200, 500, 500, 500, 300, 300],
            lanes: [1, 1, 2, 3, 3, 1, 1, 2, 3, 3]);
        var pos = ProMatchAnalyzer.AssignPositions(ProMatchAnalyzer.Teams(rows).Single(t => t.Radiant).Players)!;
        Assert.Equal(1, pos[0]);
        Assert.Equal(3, pos[3]);
    }

    [Fact]
    public void Posicoes_TrilaneCaiNoRankingPorGpm()
    {
        var rows = Match(1, true, 2000,
            heroes: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
            gpm: [700, 300, 600, 500, 200, 500, 500, 500, 300, 300],
            lanes: [1, 1, 2, 1, 3, 1, 1, 2, 3, 3]);
        var pos = ProMatchAnalyzer.AssignPositions(ProMatchAnalyzer.Teams(rows).Single(t => t.Radiant).Players)!;
        Assert.Equal(2, pos[2]);
        Assert.Equal(1, pos[0]);
        Assert.Equal(3, pos[3]);
    }

    [Fact]
    public void Posicoes_DistribuicaoSomaUm()
    {
        var rows = new List<ProPlayerRow>();
        for (var m = 0; m < 12; m++)
            rows.AddRange(Match(m, m % 2 == 0, 2000, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
                [600, 500, 400, 300, 200, 600, 500, 400, 300, 200], [1, 2, 3, 3, 1, 1, 2, 3, 3, 1]));
        var dist = ProMatchAnalyzer.PositionDistributions(rows);
        Assert.Equal(1.0, dist[1][0], 6); // herói 1 sempre pos 1
        Assert.Equal(1.0, dist[2][1], 6); // herói 2 sempre pos 2
        Assert.All(dist.Values, d => Assert.Equal(1.0, d.Sum(), 6));
    }

    [Fact]
    public void Curva_HeroiQueVenceJogoLongoTemLateAlto()
    {
        var rows = new List<ProPlayerRow>();
        for (var m = 0; m < 60; m++)
        {
            var longGame = m % 2 == 0;
            // Herói 1 (Radiant) vence os jogos longos e perde os curtos
            rows.AddRange(Match(m, radiantWin: longGame, duration: longGame ? 50 * 60 : 20 * 60,
                [1, 2, 3, 4, 5, 6, 7, 8, 9, 10], [600, 500, 400, 300, 200, 600, 500, 400, 300, 200], [1, 2, 3, 3, 1, 1, 2, 3, 3, 1]));
        }
        var curves = ProMatchAnalyzer.Curves(rows);
        Assert.True(curves[1].Late > 1.1);
        Assert.True(curves[1].Early < 0.9);
        Assert.True(curves[6].Early > 1.1); // o lado Dire é o espelho
    }

    [Fact]
    public void FallbackDeCurva_MediaDosRoles()
    {
        var c = RoleFallbacks.Curve(["Carry", "Nuker"]);
        Assert.Equal((0.85 + 1.1) / 2, c.Early, 6);
        Assert.Equal((1.2 + 0.9) / 2, c.Late, 6);
        Assert.Equal((1.0, 1.0, 1.0), RoleFallbacks.Curve(["Escape"]));
    }

    [Fact]
    public void Viabilidade_Exige15PorCentoNaPosicao()
    {
        var h = new HeroMeta { Name = "Lion", PositionDistribution = [0, 0.02, 0, 0.55, 0.43] };
        Assert.Equal([4, 5], h.ViablePositions());
    }
}
