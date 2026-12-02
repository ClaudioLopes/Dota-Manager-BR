using DotaManager.Application.Career;
using DotaManager.Domain.Career;
using DotaManager.Domain.Draft;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Career;
using DotaManager.Simulation.Config;
using DotaManager.Tests.Simulation;
using Attribute = DotaManager.Domain.Players.Attribute;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Tests.Career;

/// <summary>Contexto da carreira montado a partir dos arquivos de /data.</summary>
public sealed class CareerFixture
{
    public CareerContext Ctx { get; }

    public CareerFixture()
    {
        var sim = new SimFixture();
        var config = CareerConfig.FromJson(File.ReadAllText(TestPaths.Data("career.json")));
        Ctx = new CareerContext(sim.Meta, sim.Balance, config, sim.Order, sim.Weights, sim.Archetypes, sim.Names, new HashSet<string>(), null);
    }

    public CareerState NewCareer(int seed = 1) => WorldGenerator.Create(Ctx, new NewCareerOptions { Seed = seed, Region = "SA" });
}

[CollectionDefinition("career")]
public sealed class CareerCollection : ICollectionFixture<CareerFixture>;

[Collection("career")]
public class CareerTests(CareerFixture f)
{
    private CareerContext Ctx => f.Ctx;

    [Fact]
    public void TurnoCompleto_CadaTimeJogaUmaVezPorRodadaEContraTodos()
    {
        var rounds = Competition.RoundRobin([1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.Equal(7, rounds.Count);
        Assert.All(rounds, r => Assert.Equal(8, r.SelectMany(m => new[] { m.A, m.B }).Distinct().Count()));
        var pairs = rounds.SelectMany(r => r).Select(m => (Math.Min(m.A, m.B), Math.Max(m.A, m.B))).ToList();
        Assert.Equal(28, pairs.Distinct().Count());
    }

    [Fact]
    public void Mundo_6RegioesCom8TimesEElencosCompletos()
    {
        var c = f.NewCareer();
        Assert.Equal(6, c.Regions.Count);
        Assert.All(c.Regions, r => Assert.Equal(8, c.TeamsIn(r.Code).Count()));
        Assert.Single(c.Teams.Values, t => t.IsHuman);
        Assert.All(c.Teams.Values, t =>
        {
            Assert.InRange(t.Roster.Count, 5, 7);
            Assert.DoesNotContain(-1, t.Starters);
            for (var pos = 1; pos <= 5; pos++) Assert.Equal(pos, c.Players[t.Starters[pos - 1]].Position);
            Assert.All(t.Roster, id => Assert.Equal(t.Id, c.Contracts[id].TeamId));
            Assert.True(Economy.WeeklyExpenses(c, t) <= Economy.WeeklyBudget(Ctx, c, t) + 1, $"{t.Name} começa acima do teto");
        });
        Assert.Equal(Ctx.Config.World.FreeAgentsPerRegion * 6, c.FreeAgents.Count());
        Assert.Equal(6 * 14 * 4, c.Fixtures.Count(x => x.Tournament == TournamentType.Liga));
    }

    [Fact]
    public void TemporadaInteira_LigaPlayoffsQualificatorioEInternational()
    {
        var c = f.NewCareer(7);
        while (c.Season == 1) CareerEngine.AdvanceWeek(Ctx, c, new AdvanceOptions { Autopilot = true, NarrateHuman = false });

        var s1 = c.Fixtures.Where(x => x.Season == 1).ToList();
        Assert.All(s1, x => Assert.True(x.Played, $"{x.Stage} não foi jogada"));
        Assert.Equal(6, c.Champions.Count(x => x.Season == 1 && x.Tournament.StartsWith("Liga")));
        Assert.Single(c.Champions, x => x.Season == 1 && x.Tournament == "The International");
        Assert.Equal(16, s1.Where(x => x.Stage == "TI-Swiss1").SelectMany(x => new[] { x.TeamA, x.TeamB }).Distinct().Count());
        Assert.Equal(5, s1.Where(x => x.Stage == "TI-GF").Single().BestOf);
        Assert.All(s1.Where(x => x.Played), x => Assert.Equal(x.BestOf / 2 + 1, Math.Max(x.WinsA, x.WinsB)));

        // Virada: temporada 2, semana 1, calendário novo e elencos válidos.
        Assert.Equal(2, c.Season);
        Assert.Equal(1, c.Week);
        Assert.Equal(6 * 56, c.Fixtures.Count(x => x.Season == 2 && x.Tournament == TournamentType.Liga));
        Assert.All(c.Teams.Values, t => Assert.InRange(t.Roster.Count, 5, 7));
        // Ninguém está em dois elencos.
        var rostered = c.Teams.Values.SelectMany(t => t.Roster).ToList();
        Assert.Equal(rostered.Count, rostered.Distinct().Count());
        Assert.Equal(6, c.Regions.Sum(r => c.TeamsIn(r.Code).Count()) / 8);
    }

    [Fact]
    public void MesmoSeed_MesmaCarreira()
    {
        var a = f.NewCareer(3);
        var b = f.NewCareer(3);
        for (var i = 0; i < 5; i++)
        {
            CareerEngine.AdvanceWeek(Ctx, a, new AdvanceOptions { Autopilot = true, NarrateHuman = false });
            CareerEngine.AdvanceWeek(Ctx, b, new AdvanceOptions { Autopilot = true, NarrateHuman = false });
        }
        Assert.Equal(a.Fixtures.Select(x => (x.Id, x.WinsA, x.WinsB)), b.Fixtures.Select(x => (x.Id, x.WinsA, x.WinsB)));
        Assert.Equal(a.Teams.Values.Select(t => t.Cash), b.Teams.Values.Select(t => t.Cash));
    }

    [Fact]
    public void Treino_FormulaDaSecao52()
    {
        var p = new Player { Nick = "x", Age = 20, Potential = 18, Attributes = new PlayerAttributes(12) };
        var coach = new Coach { Name = "c", Quality = 10 };
        // 0,12 × 2 slots × 1,4 (idade) × 0,6 (potencial) × 1,0 (coach 0,8 + 10/50) × 1,0 (fadiga)
        Assert.Equal(0.12 * 2 * 1.4 * 0.6 * 1.0, WeeklyCare.Gain(Ctx, p, Attribute.Mechanics, 2, coach, mentorInTeam: false), 6);
        p.Attributes[Attribute.Mechanics] = 18;
        Assert.Equal(0, WeeklyCare.Gain(Ctx, p, Attribute.Mechanics, 2, coach, false));
        p.Attributes[Attribute.Mechanics] = 12;
        p.Fatigue = 80;
        Assert.Equal(0.12 * 2 * 1.4 * 0.6 * 0.4, WeeklyCare.Gain(Ctx, p, Attribute.Mechanics, 2, coach, false), 6);
        p.Fatigue = 0;
        p.Age = 19; // Mentor só vale para menores de 20 (mesmo fator de idade, 1,4)
        p.Traits.Add(Trait.Profissional);
        Assert.Equal(0.12 * 2 * 1.4 * 0.6 * 1.15 * 1.10, WeeklyCare.Gain(Ctx, p, Attribute.Mechanics, 2, coach, mentorInTeam: true), 6);
    }

    [Fact]
    public void Descanso_ReduzFadigaETreinoPesadoAumenta()
    {
        var c = f.NewCareer();
        var team = c.HumanTeam;
        var p = c.Players[team.Starters[0]];
        p.Fatigue = 50;
        team.Training = TrainingPlan.Of((TrainingType.Descanso, 2), (TrainingType.ReplayReview, 8));
        WeeklyCare.Train(Ctx, c, team, new DotaManager.Simulation.Random.SeededRandom(1), new WeekState());
        var expected = 50 - 30 + 24 * (p.Has(Trait.Profissional) ? 0.9 : 1);
        Assert.Equal(Math.Clamp(expected, 0, 100), p.Fatigue, 6);
    }

    [Fact]
    public void Burnout_TiraOJogadorDuasSemanas()
    {
        var c = f.NewCareer();
        foreach (var p in c.Players.Values) p.Fatigue = 100;
        WeeklyCare.EndOfWeek(Ctx, c, new DotaManager.Simulation.Random.SeededRandom(5), new WeekState());
        Assert.NotEmpty(c.Unavailable);
        var ratio = c.Unavailable.Count / (double)c.Teams.Values.Sum(t => t.Roster.Count);
        Assert.InRange(ratio, 0.05, 0.3); // 15% de chance por jogador
        Assert.All(c.Unavailable.Values, w => Assert.Equal(Ctx.Config.Wellbeing.BurnoutWeeks, w));
    }

    [Theory]
    [InlineData(10, SeasonGoal.NaoSerRebaixado)]
    [InlineData(40, SeasonGoal.Top4Liga)]
    [InlineData(60, SeasonGoal.ClassificarTi)]
    [InlineData(80, SeasonGoal.Top8Ti)]
    [InlineData(90, SeasonGoal.VencerTi)]
    public void Diretoria_MetaPeloPrestigio(double prestige, SeasonGoal goal) => Assert.Equal(goal, Board.GoalFor(prestige));

    [Fact]
    public void Diretoria_ConfiancaZeroDemite()
    {
        var c = f.NewCareer();
        Board.AdjustConfidence(c, -1000, "teste");
        Assert.True(c.Fired);
        Assert.Throws<InvalidOperationException>(() => new CareerService(Ctx).AdvanceWeek(c));
    }

    [Fact]
    public void Economia_SalarioEValorCrescemComOverallETemTeto()
    {
        var weak = new Player { Nick = "w", Age = 23, Attributes = new PlayerAttributes(10), Position = 1 };
        var good = new Player { Nick = "g", Age = 23, Attributes = new PlayerAttributes(14), Position = 1 };
        var star = new Player { Nick = "s", Age = 23, Attributes = new PlayerAttributes(20), Position = 1 };
        Assert.True(Economy.SalaryDemand(Ctx, weak) < Economy.SalaryDemand(Ctx, good));
        Assert.True(Economy.SalaryDemand(Ctx, star) <= Ctx.Config.Economy.SalaryMax);
        Assert.True(Economy.MarketValue(Ctx, weak) < Economy.MarketValue(Ctx, good));
        Assert.InRange(Economy.SalaryDemand(Ctx, weak), Ctx.Config.Economy.SalaryBase, Ctx.Config.Economy.SalaryBase + 1);
    }

    [Fact]
    public void Economia_TetoDeFolhaReageAoCaixa()
    {
        var c = f.NewCareer();
        var t = c.Teams.Values.First(x => !x.IsHuman);
        t.Cash = Ctx.Config.Ai.CashBufferWeeks * t.WeeklySponsor;
        var atReserve = Economy.WeeklyBudget(Ctx, c, t);
        t.Cash = -200_000;
        Assert.True(Economy.WeeklyBudget(Ctx, c, t) < atReserve);
        t.Cash = 10_000_000;
        Assert.True(Economy.WeeklyBudget(Ctx, c, t) <= t.WeeklySponsor * (Ctx.Config.Ai.PayrollToSponsor + Ctx.Config.Ai.MaxExcessShare) + 1);
    }

    [Fact]
    public void Proposta_AgenteLivreAceitaOPedidoERecusaMenos()
    {
        var c = f.NewCareer();
        var fa = c.FreeAgents.First(p => !p.Has(Trait.EgoAlto) && !p.Has(Trait.Mercenario));
        var demand = Economy.SalaryDemand(Ctx, fa);
        Assert.False(Offers.Evaluate(Ctx, c, c.HumanTeam, new Offer(fa.Id, demand * 0.5, 2, ContractRole.Titular)).Accepted);
        var service = new CareerService(Ctx);
        var r = service.MakeOffer(c, new Offer(fa.Id, demand, 2, ContractRole.Titular));
        Assert.True(r.Ok, r.Message);
        Assert.Contains(fa.Id, c.HumanTeam.Roster);
        Assert.Equal(c.Season + 1, c.Contracts[fa.Id].EndSeason);
    }

    [Fact]
    public void Proposta_JogadorComContratoSoNaJanelaEComTaxa()
    {
        var c = f.NewCareer();
        var target = c.Teams.Values.First(t => !t.IsHuman).Starters[0];
        var value = Economy.MarketValue(Ctx, c.Players[target]);
        var salary = Economy.SalaryDemand(Ctx, c.Players[target]) * 1.5;
        c.Week = 5; // fora da janela
        Assert.Contains("janela", Offers.Evaluate(Ctx, c, c.HumanTeam, new Offer(target, salary, 2, ContractRole.Titular, value * 2)).Reason);
        c.Week = 1;
        Assert.False(Offers.Evaluate(Ctx, c, c.HumanTeam, new Offer(target, salary, 2, ContractRole.Titular, value)).Accepted);
    }

    [Fact]
    public void Proposta_TitularCustaMaisAoClubeENaoAceitaSerReserva()
    {
        var c = f.NewCareer();
        c.Week = 1;
        var owner = c.Teams.Values.First(t => !t.IsHuman && t.Division == 1 && t.Roster.Count > 5);
        var target = c.Players[owner.Starters[2]];
        var value = Economy.MarketValue(Ctx, target);
        var salary = Economy.SalaryDemand(Ctx, target) * 2;
        Assert.Equal(value * (Ctx.Config.Economy.TransferAcceptRatio + Ctx.Config.Economy.StarterFeeBonus), Offers.ClubPrice(Ctx, owner, target), 1);
        var cheap = Offers.Evaluate(Ctx, c, c.HumanTeam, new Offer(target.Id, salary, 2, ContractRole.Titular, value * 1.15));
        Assert.False(cheap.Accepted);
        Assert.Contains("titular", cheap.Reason);
        c.HumanTeam.Cash = 10_000_000;
        var reserve = Offers.Evaluate(Ctx, c, c.HumanTeam, new Offer(target.Id, salary, 2, ContractRole.Reserva, value * 1.35));
        Assert.False(reserve.Accepted);
        Assert.Contains("reserva", reserve.Reason);
    }

    [Fact]
    public void Proposta_TimeDeMenosPrestigioPrecisaPagarMais()
    {
        var c = f.NewCareer();
        c.Week = 1;
        var human = c.HumanTeam;
        human.Cash = 10_000_000;
        var owner = c.Teams.Values.First(t => !t.IsHuman && t.Division == 1 && t.Roster.Count > 5
            && t.Roster.Any(id => !t.Starters.Contains(id) && !c.Players[id].Has(Trait.Mercenario)));
        var target = c.Players[owner.Roster.First(id => !owner.Starters.Contains(id) && !c.Players[id].Has(Trait.Mercenario))];
        var fee = Offers.ClubPrice(Ctx, owner, target) + 1000;
        var current = c.Contracts[target.Id].WeeklySalary;
        var reference = Math.Max(Economy.SalaryDemand(Ctx, target), current);

        // Mesmo prestígio: 11% acima da referência basta em qualquer caso de força dos elencos.
        human.Prestige = owner.Prestige;
        var equal = Offers.Evaluate(Ctx, c, human, new Offer(target.Id, reference * 1.11, 2, ContractRole.Titular, fee));
        Assert.True(equal.Accepted, equal.Reason);

        // 60 pontos a menos: pede até +30%, e a mensagem diz por quê.
        human.Prestige = owner.Prestige - 60;
        var low = Offers.Evaluate(Ctx, c, human, new Offer(target.Id, reference * 1.11, 2, ContractRole.Titular, fee));
        Assert.False(low.Accepted);
        Assert.Contains("prestígio", low.Reason);
        Assert.True(Offers.Evaluate(Ctx, c, human, new Offer(target.Id, reference * 1.45, 2, ContractRole.Titular, fee)).Accepted);
    }

    [Fact]
    public void PartidaAoVivo_ChamadasTaticasERegistroNoFim()
    {
        var c = f.NewCareer(12);
        var s = new CareerService(Ctx);
        Assert.True(s.SetDraftInstructions(c, DraftInterference.AoVivo, [], DraftStyle.Nenhum).Ok);
        for (var i = 0; i < 8 && c.LiveGame is null; i++) s.AdvanceWeek(c);
        Assert.NotNull(c.LiveGame);

        // Draft: segue a 1ª sugestão da IA (bans: o herói disponível mais forte).
        while (!c.LiveGame!.DraftDone)
        {
            var engine = s.LiveDraft(c)!;
            var (hero, slot) = engine.CurrentStep.IsPick
                ? (Ctx.Meta.HeroIds[engine.Suggest(c.LiveGame.HumanSide)[0].HeroIndex], engine.Suggest(c.LiveGame.HumanSide)[0].Slot)
                : (Ctx.Meta.HeroIds[Enumerable.Range(0, Ctx.Meta.Count).Where(engine.IsAvailable).OrderByDescending(h => Ctx.Meta.Power[h]).First()], -1);
            Assert.True(s.LiveDraftAction(c, hero, slot).Ok);
        }
        Assert.Throws<InvalidOperationException>(() => s.AdvanceWeek(c));

        var fixture = c.Fixtures.First(x => x.Id == c.LiveGame.FixtureId);
        var game = c.LiveGame.GameNumber;
        var wins = fixture.WinsA + fixture.WinsB;
        var before = s.LiveMatch(c)!;
        Assert.False(s.CallStance(c, MatchStance.Lutar, 5).Ok); // fase de rotas
        Assert.True(s.AdvanceLiveMatch(c, 15).Ok);
        Assert.False(s.CallStance(c, MatchStance.Lutar, 18).Ok); // ainda não aconteceu
        var captain = c.Players[c.HumanTeam.CaptainId];
        var morale = captain.Morale;
        var call = s.CallStance(c, MatchStance.Lutar, 14);
        Assert.True(call.Ok, call.Message);
        Assert.True(captain.Morale < morale || morale == 0);
        Assert.Equal(14, c.LiveGame.Revealed);
        var after = s.LiveMatch(c)!;
        Assert.Equal(before.Events.Where(e => e.Minute <= 14).Select(e => e.Text), after.Events.Where(e => e.Minute <= 14).Select(e => e.Text));
        Assert.False(s.CallStance(c, MatchStance.Lutar, 14).Ok); // já está assim
        Assert.False(s.CallStance(c, MatchStance.Farmar, 10).Ok); // antes da última chamada
        Assert.True(s.CallStance(c, MatchStance.Farmar, 14).Ok);
        Assert.True(s.CallStance(c, MatchStance.Objetivos, 14).Ok);
        Assert.False(s.CallStance(c, MatchStance.Equilibrado, 14).Ok); // só 3 por jogo

        // Revelar até o fim registra o jogo com as chamadas: o relatório é a mesma partida mostrada ao vivo.
        var final = s.LiveMatch(c)!;
        var done = s.AdvanceLiveMatch(c, 999);
        Assert.True(done.Ok);
        Assert.StartsWith("Partida concluída", done.Message);
        Assert.Null(c.LiveGame);
        Assert.Equal(wins + 1, fixture.WinsA + fixture.WinsB);
        var report = c.MatchReports.Single(r => r.Id == SeriesPlayer.ReportId(fixture, game));
        Assert.Equal(final.Events.Select(e => e.Text), report.Events.Select(e => e.Text));
        Assert.Equal(final.DurationMin, report.DurationMin);
    }

    [Fact]
    public void VerAoVivo_SemDraftAoVivoAPartidaPausaJaComODraftFeito()
    {
        var c = f.NewCareer(13);
        var s = new CareerService(Ctx);
        Assert.True(c.WatchLive);
        Assert.True(s.SetDraftInstructions(c, DraftInterference.Diretrizes, [], DraftStyle.Nenhum).Ok);
        for (var i = 0; i < 8 && c.LiveGame is null; i++) s.AdvanceWeek(c);
        Assert.NotNull(c.LiveGame);
        Assert.True(c.LiveGame!.DraftDone);
        Assert.False(c.LiveGame.HumanDrafted);
        Assert.Equal(Ctx.DraftOrder.Count, c.LiveGame.Actions.Count);
        Assert.Throws<InvalidOperationException>(() => s.AdvanceWeek(c));

        // Sem conduzir o draft, o fim do jogo não cobra moral do capitão.
        var captain = c.Players[c.HumanTeam.CaptainId];
        var morale = captain.Morale;
        Assert.True(s.FinishLiveMatch(c).Ok);
        Assert.Null(c.LiveGame);
        Assert.Equal(morale, captain.Morale);

        // Desligado: a semana inteira corre sem parar.
        Assert.True(s.SetWatchLive(c, false).Ok);
        while (c.LiveGame is not null || !s.AdvanceWeek(c).Completed) if (c.LiveGame is not null) s.FinishLiveMatch(c);
        var report = s.AdvanceWeek(c);
        Assert.True(report.Completed);
        Assert.Null(c.LiveGame);
    }

    [Fact]
    public void Demitido_RecebePropostasDaRegiaoEAssumeOutroTime()
    {
        var c = f.NewCareer(14);
        var s = new CareerService(Ctx);
        Assert.Empty(s.JobOffers(c));
        var old = c.HumanTeam;
        Board.AdjustConfidence(c, -100, "teste");
        Assert.True(c.Fired);
        Assert.Throws<InvalidOperationException>(() => s.AdvanceWeek(c));

        var offers = s.JobOffers(c);
        Assert.Equal(Ctx.Config.Board.JobOffers, offers.Count);
        Assert.Equal(offers.Count, offers.Distinct().Count());
        Assert.All(offers, id =>
        {
            var t = c.Teams[id];
            Assert.False(t.IsHuman);
            Assert.Equal(old.Region, t.Region);
            Assert.True(t.Prestige <= old.Prestige + Ctx.Config.Board.JobOfferPrestigeSlack);
        });
        // As propostas ficam guardadas: consultar de novo devolve as mesmas.
        Assert.Equal(offers.ToList(), s.JobOffers(c).ToList());

        var outsider = c.Teams.Values.First(t => !t.IsHuman && !offers.Contains(t.Id));
        Assert.False(s.AcceptJob(c, outsider.Id).Ok);

        var pick = offers[0];
        var r = s.AcceptJob(c, pick);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(pick, c.HumanTeamId);
        Assert.True(c.HumanTeam.IsHuman);
        Assert.False(old.IsHuman);
        Assert.False(c.Fired);
        Assert.Empty(c.JobOffers);
        Assert.Equal(Ctx.Config.Board.RehireConfidence, c.BoardConfidence);
        Assert.Equal(c.HumanTeam.Division == 2 ? SeasonGoal.SubirDeDivisao : Board.GoalFor(c.HumanTeam.Prestige), c.Goal);
        Assert.Contains(c.Inbox, m => m.Title.StartsWith("Novo emprego"));

        // A carreira segue com o time novo.
        s.SetWatchLive(c, false);
        Assert.True(s.AdvanceWeek(c).Completed);
        Assert.Equal(pick, c.HumanTeamId);
    }

    [Fact]
    public void Comandos_ValidamTreinoEscalacaoEDraft()
    {
        var c = f.NewCareer();
        var s = new CareerService(Ctx);
        Assert.False(s.SetTrainingPlan(c, TrainingPlan.Of((TrainingType.Descanso, 9))).Ok);
        Assert.True(s.SetTrainingPlan(c, TrainingPlan.Of((TrainingType.Descanso, 4), (TrainingType.Laning, 6))).Ok);
        var starters = c.HumanTeam.Starters.ToArray();
        Assert.False(s.SetLineup(c, [starters[0], starters[0], starters[2], starters[3], starters[4]], starters[0]).Ok);
        Assert.True(s.SetLineup(c, starters, starters[4]).Ok);
        Assert.False(s.SetDraftInstructions(c, DraftInterference.Diretrizes, [1, 2, 3, 4], DraftStyle.Luta).Ok);
        Assert.True(s.SetDraftInstructions(c, DraftInterference.Diretrizes, [Ctx.Meta.HeroIds[0]], DraftStyle.Luta).Ok);
    }
}
