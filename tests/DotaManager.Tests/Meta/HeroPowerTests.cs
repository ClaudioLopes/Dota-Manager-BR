using DotaManager.Domain.Meta;
using DotaManager.Meta.Calculation;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Tests.Meta;

public class HeroPowerTests
{
    private static HeroStatDto Hero(int id, int pick, int win, int ban, int p7 = 1000, int w7 = 500) => new()
    {
        Id = id, LocalizedName = $"Hero{id}", ProPick = pick, ProWin = win, ProBan = ban, Pick7 = p7, Win7 = w7,
        Img = "/apps/dota2/images/dota_react/heroes/h.png?", Roles = ["Carry"],
    };

    [Fact]
    public void WinratePro_EncolheEmDirecaoA50()
    {
        var heroes = HeroPowerCalculator.Compute([Hero(1, pick: 4, win: 4, ban: 0), Hero(2, 100, 50, 0)]);
        // (4 + 20) / (4 + 40)
        Assert.Equal(24.0 / 44.0, heroes[0].WrPro, 6);
        Assert.Equal(0.5, heroes[1].WrPro, 6);
    }

    [Fact]
    public void Presenca_UsaPicksMaisBansSobrePartidasPro()
    {
        // Soma de picks = 200 → 20 partidas pro
        var heroes = HeroPowerCalculator.Compute([Hero(1, 100, 50, 10), Hero(2, 100, 50, 0)]);
        Assert.Equal(110.0 / 20.0, heroes[0].Presence, 6);
        Assert.Equal(100.0 / 20.0, heroes[1].Presence, 6);
    }

    [Fact]
    public void WinrateHigh_SemPicksViraMeio()
    {
        var heroes = HeroPowerCalculator.Compute([Hero(1, 10, 5, 0, p7: 0, w7: 0)]);
        Assert.Equal(0.5, heroes[0].WrHigh);
    }

    [Fact]
    public void HeroPower_FicaEntre20E90()
    {
        Assert.Equal(90, HeroPowerCalculator.PowerFromScore(10));
        Assert.Equal(20, HeroPowerCalculator.PowerFromScore(-10));
        Assert.Equal(62, HeroPowerCalculator.PowerFromScore(1), 6);
    }

    [Fact]
    public void HeroiMaisPresenteEVencedor_TemMaisForca()
    {
        var heroes = HeroPowerCalculator.Compute([Hero(1, 200, 130, 300, 1000, 560), Hero(2, 50, 20, 5, 1000, 470), Hero(3, 100, 50, 50)]);
        Assert.True(heroes[0].HeroPower > heroes[2].HeroPower);
        Assert.True(heroes[2].HeroPower > heroes[1].HeroPower);
    }

    [Fact]
    public void Tiers_SeguemOsPercentis()
    {
        var stats = Enumerable.Range(1, 100).Select(i => Hero(i, 10 + i, 5 + i / 2, i)).ToList();
        var heroes = HeroPowerCalculator.Compute(stats);
        var count = heroes.GroupBy(h => h.Tier).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(8, count[HeroTier.S]);
        Assert.Equal(17, count[HeroTier.A]);
        Assert.Equal(35, count[HeroTier.B]);
        Assert.Equal(25, count[HeroTier.C]);
        Assert.Equal(15, count[HeroTier.D]);
    }

    [Fact]
    public void Imagem_UsaCdnDaSteamSemInterrogacao()
    {
        var h = HeroPowerCalculator.Compute([Hero(1, 1, 1, 1)])[0];
        Assert.Equal("https://cdn.cloudflare.steamstatic.com/apps/dota2/images/dota_react/heroes/h.png", h.ImgUrl);
    }

    [Fact]
    public void ZScore_DesvioZeroDaZero()
    {
        Assert.All(MetaMath.ZScores([3.0, 3.0, 3.0]), z => Assert.Equal(0, z));
        var z2 = MetaMath.ZScores([1.0, 3.0]);
        Assert.Equal(-1, z2[0], 6);
        Assert.Equal(1, z2[1], 6);
    }
}
