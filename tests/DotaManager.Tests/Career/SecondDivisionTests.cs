using DotaManager.Domain.Career;
using DotaManager.Simulation.Career;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Tests.Career;

/// <summary>Segunda divisão jogável na região do time humano.</summary>
[Collection("career")]
public class SecondDivisionTests(CareerFixture f)
{
    private CareerContext Ctx => f.Ctx;

    private static void Autopilot(CareerContext ctx, CareerState c, Func<bool> until)
    {
        while (!until()) CareerEngine.AdvanceWeek(ctx, c, new AdvanceOptions { Autopilot = true, NarrateHuman = false });
    }

    /// <summary>Marca todas as séries do time como derrotas por 0x2 (para forçar o último lugar).</summary>
    private static void LoseEverything(CareerState c, int teamId, TournamentType type)
    {
        foreach (var x in c.Fixtures.Where(x => x.Season == c.Season && x.Tournament == type && (x.TeamA == teamId || x.TeamB == teamId)))
        {
            (x.WinsA, x.WinsB) = x.TeamA == teamId ? (0, 2) : (2, 0);
        }
    }

    [Fact]
    public void CarreiraNova_SegundaDivisaoSoNaRegiaoDoHumanoComCalendarioProprio()
    {
        var c = f.NewCareer();
        var region = c.HumanTeam.Region;
        Assert.Equal(8, c.TeamsIn(region).Count());
        Assert.Equal(8, c.TeamsIn(region, 2).Count());
        Assert.All(c.Regions.Where(r => r.Code != region), r => Assert.Empty(c.TeamsIn(r.Code, 2)));
        Assert.Equal(56, c.Fixtures.Count(x => x.Tournament == TournamentType.SegundaDivisao));
        Assert.All(c.Fixtures.Where(x => x.Tournament == TournamentType.SegundaDivisao),
            x => Assert.True(c.Teams[x.TeamA].Division == 2 && c.Teams[x.TeamB].Division == 2));
        // Mais fracos e com menos prestígio que a liga regional.
        Assert.True(c.TeamsIn(region, 2).Average(t => Economy.TeamStrength(Ctx, c, t)) < c.TeamsIn(region).Average(t => Economy.TeamStrength(Ctx, c, t)));
        Assert.All(c.TeamsIn(region, 2), t => Assert.InRange(t.Prestige, 0, Ctx.Config.World.SecondDivisionPrestigeMax + 0.1));
    }

    [Fact]
    public void Virada_CampeaoDaSegundaSobeEUltimoDaLigaCai()
    {
        var c = f.NewCareer(8);
        var region = c.HumanTeam.Region;
        Autopilot(Ctx, c, () => c.Week == Ctx.Config.Calendar.SeasonWeeks);
        var d1 = Competition.Standings(c, region);
        var d2 = Competition.Standings(c, region, 2);
        var down = d1[^1].TeamId;
        var up = d2[0].TeamId;
        Assert.Contains(c.Champions, x => x.Season == 1 && x.Tournament == $"Segunda divisão {region}" && x.TeamId == up);

        Autopilot(Ctx, c, () => c.Season == 2);
        if (!c.Teams[down].IsHuman) Assert.Equal(2, c.Teams[down].Division);
        Assert.Equal(1, c.Teams[up].Division);
        Assert.Equal(8, c.TeamsIn(region).Count());
        Assert.Equal(8, c.TeamsIn(region, 2).Count());
        Assert.Equal(56, c.Fixtures.Count(x => x.Season == 2 && x.Tournament == TournamentType.SegundaDivisao));
    }

    [Fact]
    public void HumanoUltimo_CaiJogaASegundaDivisaoEAMetaViraSubir()
    {
        var c = f.NewCareer(3);
        var human = c.HumanTeam;
        Autopilot(Ctx, c, () => c.Week == Ctx.Config.Calendar.SeasonWeeks);
        LoseEverything(c, human.Id, TournamentType.Liga);
        Assert.Equal(human.Id, Competition.Standings(c, human.Region)[^1].TeamId);

        OffSeason.Rollover(Ctx, c, new SeededRandom(9));
        Assert.Equal(2, human.Division);
        Assert.Equal(SeasonGoal.SubirDeDivisao, c.Goal);
        Assert.Contains(c.Inbox, m => m.Title.Contains("Rebaixados"));
        var mine = c.Fixtures.Where(x => x.Season == 2 && (x.TeamA == human.Id || x.TeamB == human.Id)).ToList();
        Assert.Equal(14, mine.Count);
        Assert.All(mine, x => Assert.Equal(TournamentType.SegundaDivisao, x.Tournament));
        Assert.All(c.SponsorOffers.Where(o => o.Goal is not null), o => Assert.Equal(SeasonGoal.SubirDeDivisao, o.Goal));

        // Temporada na segunda divisão: perder tudo de novo derruba a confiança; ser campeão devolve o time à liga.
        Autopilot(Ctx, c, () => c.Week == Ctx.Config.Calendar.SeasonWeeks);
        foreach (var x in c.Fixtures.Where(x => x.Season == 2 && x.Tournament == TournamentType.SegundaDivisao && (x.TeamA == human.Id || x.TeamB == human.Id)))
            (x.WinsA, x.WinsB) = x.TeamA == human.Id ? (2, 0) : (0, 2);
        Assert.Equal(1, SecondDivision.Rank(c, human));
        Assert.True(Board.Met(c, SeasonGoal.SubirDeDivisao));
        var confidence = c.BoardConfidence;
        OffSeason.Rollover(Ctx, c, new SeededRandom(10));
        Assert.Equal(1, human.Division);
        Assert.True(c.BoardConfidence >= Math.Min(100, confidence + Ctx.Config.Board.GoalMet) - 0.01 || c.BoardConfidence == 100);
        Assert.NotEqual(SeasonGoal.SubirDeDivisao, c.Goal);
    }

    [Fact]
    public void CarreiraAntiga_SemSegundaDivisaoGanhaElaNaVirada()
    {
        var c = f.NewCareer(5);
        var region = c.HumanTeam.Region;
        // Simula uma carreira salva antes da segunda divisão existir.
        foreach (var t in c.TeamsIn(region, 2).ToList())
        {
            foreach (var pid in t.Roster) c.Contracts.Remove(pid);
            c.Teams.Remove(t.Id);
        }
        c.Fixtures.RemoveAll(x => x.Tournament == TournamentType.SegundaDivisao);

        OffSeason.Rollover(Ctx, c, new SeededRandom(1));
        Assert.Equal(8, c.TeamsIn(region, 2).Count());
        Assert.Equal(8, c.TeamsIn(region).Count());
        Assert.Equal(56, c.Fixtures.Count(x => x.Season == 2 && x.Tournament == TournamentType.SegundaDivisao));
        Assert.Equal(1, c.HumanTeam.Division);
    }
}
