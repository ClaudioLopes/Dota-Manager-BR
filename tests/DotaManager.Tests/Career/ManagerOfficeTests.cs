using DotaManager.Application.Career;
using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Career;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Tests.Career;

/// <summary>Renovação, propostas recebidas, coaches, patrocínio com meta e scouting do manager humano.</summary>
[Collection("career")]
public class ManagerOfficeTests(CareerFixture f)
{
    private CareerContext Ctx => f.Ctx;

    private static Player Plain(CareerState c, IEnumerable<int> ids) =>
        ids.Select(id => c.Players[id]).First(p => !p.Has(Trait.EgoAlto) && !p.Has(Trait.Mercenario));

    [Fact]
    public void Renovacao_SoNoUltimoAnoEComOSalarioMinimo()
    {
        var c = f.NewCareer();
        var s = new CareerService(Ctx);
        var p = Plain(c, c.HumanTeam.Starters);
        p.Morale = 50;
        var k = c.Contracts[p.Id];
        k.EndSeason = c.Season + 1;
        Assert.Contains("último ano", s.RenewContract(c, p.Id, 99_999, 2, ContractRole.Titular).Message);

        k.EndSeason = c.Season;
        var min = Renewal.MinimumSalary(Ctx, p, ContractRole.Titular)!.Value;
        Assert.Equal(Economy.RoundTo(Economy.SalaryDemand(Ctx, p) * (1 - Ctx.Config.Office.RenewStarterDiscount), 10), min);
        Assert.False(s.RenewContract(c, p.Id, min - 100, 2, ContractRole.Titular).Ok);
        Assert.False(s.RenewContract(c, p.Id, min, 4, ContractRole.Titular).Ok);
        var r = s.RenewContract(c, p.Id, min, 2, ContractRole.Titular);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(c.Season + 2, k.EndSeason);
        Assert.Equal(min, k.WeeklySalary);
        Assert.Equal("renovação", k.Origin);
    }

    [Fact]
    public void Renovacao_MoralAltaDaDescontoEMoralBaixaRecusa()
    {
        var c = f.NewCareer();
        var p = Plain(c, c.HumanTeam.Starters);
        c.Contracts[p.Id].EndSeason = c.Season;
        p.Morale = 90;
        var happy = Renewal.MinimumSalary(Ctx, p, ContractRole.Reserva)!.Value;
        p.Morale = 50;
        var neutral = Renewal.MinimumSalary(Ctx, p, ContractRole.Reserva)!.Value;
        Assert.True(happy < neutral);
        p.Morale = Ctx.Config.Wellbeing.RefuseRenewBelow - 1;
        Assert.Null(Renewal.MinimumSalary(Ctx, p, ContractRole.Titular));
        Assert.Contains("insatisfeito", new CareerService(Ctx).RenewContract(c, p.Id, 50_000, 1, ContractRole.Titular).Message);
    }

    [Fact]
    public void Renovacao_QuemRenovouFicaNaViradaEQuemNaoVaiEmbora()
    {
        var c = f.NewCareer();
        var team = c.HumanTeam;
        var stay = Plain(c, team.Starters);
        var leave = c.Players[team.Starters.First(id => id != stay.Id)];
        foreach (var id in team.Roster) c.Contracts[id].EndSeason = c.Season + 2;
        c.Contracts[stay.Id].EndSeason = c.Season;
        c.Contracts[leave.Id].EndSeason = c.Season;
        stay.Morale = 60;
        Assert.True(new CareerService(Ctx).RenewContract(c, stay.Id, 15_000, 1, ContractRole.Titular).Ok);

        OffSeason.Rollover(Ctx, c, new SeededRandom(5));
        Assert.Contains(stay.Id, team.Roster);
        Assert.DoesNotContain(leave.Id, team.Roster);
        // Virou agente livre (e pode ter sido contratado por outro time no reabastecimento da off-season).
        Assert.NotEqual(team.Id, c.Contracts.GetValueOrDefault(leave.Id)?.TeamId);
        Assert.InRange(team.Roster.Count, 5, 7);
    }

    [Fact]
    public void Renovacao_AvisoNaSemanaDeAviso()
    {
        var c = f.NewCareer();
        c.Contracts[c.HumanTeam.Starters[0]].EndSeason = c.Season;
        c.Week = Ctx.Config.Office.RenewalWarningWeek;
        var before = c.Inbox.Count;
        Renewal.Warn(Ctx, c);
        Assert.Equal(before + 1, c.Inbox.Count);
        Assert.Equal(InboxKind.Contrato, c.Inbox[^1].Kind);
    }

    [Fact]
    public void PropostaRecebida_ChegaNaJanelaPorJogadorQueReforcaOComprador()
    {
        var c = f.NewCareer();
        c.Week = 1;
        var created = 0;
        for (var seed = 1; seed <= 60 && created == 0; seed++)
        {
            IncomingOffers.Generate(Ctx, c, new SeededRandom(seed));
            created = c.ReceivedOffers.Count;
        }
        Assert.True(created > 0, "nenhuma proposta em 60 sorteios");
        var o = c.ReceivedOffers[0];
        var p = c.Players[o.PlayerId];
        var buyer = c.Teams[o.FromTeamId];
        Assert.Contains(p.Id, c.HumanTeam.Roster);
        Assert.False(buyer.IsHuman);
        Assert.True(o.Fee >= Economy.MarketValue(Ctx, p) * Ctx.Config.Office.IncomingOfferUnhappyFee - 1000);
        Assert.Equal(OfferStatus.Pendente, o.Status);
        Assert.Equal(c.Week, o.ExpiresWeek);

        // Fora da janela não chega nada e a pendente vence quando a semana passa.
        c.Week = 5;
        IncomingOffers.Generate(Ctx, c, new SeededRandom(1));
        Assert.Single(c.ReceivedOffers);
        Assert.Equal(OfferStatus.Expirada, o.Status);
    }

    [Fact]
    public void PorAVenda_ForaDaJanelaEsperaENaJanelaChegamPropostas()
    {
        var c = f.NewCareer(4);
        var human = c.HumanTeam;
        var pid = human.Starters[1];
        var p = c.Players[pid];

        // Fora da janela: fica na lista, sem propostas.
        c.Week = 5;
        var r = IncomingOffers.ListForSale(Ctx, c, pid, true);
        Assert.True(r.Accepted, r.Reason);
        Assert.Contains(pid, c.ForSale);
        Assert.Contains("semana 10", r.Reason);
        Assert.Empty(c.ReceivedOffers);

        // A janela abre: os interessados mandam até SaleMaxOffers propostas, abaixo do que uma proposta espontânea pagaria.
        c.Week = 10;
        IncomingOffers.Generate(Ctx, c, new SeededRandom(1));
        var offers = IncomingOffers.Pending(c).Where(o => o.PlayerId == pid).ToList();
        Assert.InRange(offers.Count, 1, Ctx.Config.Office.SaleMaxOffers);
        Assert.Equal(offers.Count, offers.Select(o => o.FromTeamId).Distinct().Count());
        var value = Economy.MarketValue(Ctx, p);
        Assert.All(offers, o => Assert.InRange(o.Fee, value * Ctx.Config.Office.SaleFeeMin * 0.9 - 1000, value * Ctx.Config.Office.SaleFeeMax + 1000));
        Assert.All(offers, o => Assert.False(c.Teams[o.FromTeamId].IsHuman));
        Assert.Contains(c.Inbox, m => m.Title.Contains(p.Nick) && m.Title.Contains("proposta"));

        // Pôr à venda de novo na mesma semana não gera outra rodada; vender tira da lista.
        var count = c.ReceivedOffers.Count;
        IncomingOffers.ListForSale(Ctx, c, pid, true);
        Assert.Equal(count, c.ReceivedOffers.Count);
        var sold = IncomingOffers.Accept(Ctx, c, offers[0].Id);
        Assert.True(sold.Accepted, sold.Reason);
        Assert.DoesNotContain(pid, c.ForSale);
        Assert.Contains(pid, c.Teams[offers[0].FromTeamId].Roster);
        Assert.All(offers.Skip(1), o => Assert.Equal(OfferStatus.Expirada, o.Status));
    }

    [Fact]
    public void PorAVenda_SoJogadorDoElencoETirarDaLista()
    {
        var c = f.NewCareer(4);
        var other = c.Teams.Values.First(t => !t.IsHuman).Roster[0];
        Assert.False(IncomingOffers.ListForSale(Ctx, c, other, true).Accepted);
        var pid = c.HumanTeam.Roster[0];
        IncomingOffers.ListForSale(Ctx, c, pid, true);
        Assert.True(IncomingOffers.ListForSale(Ctx, c, pid, false).Accepted);
        Assert.Empty(c.ForSale);
    }

    /// <summary>Primeiro par (meu jogador, jogador da IA) que a IA aceitaria trocar, ou null.</summary>
    private (int Mine, int Theirs, TradeQuote Q)? FindTrade(CareerState c)
    {
        foreach (var mine in c.HumanTeam.Roster)
            foreach (var t in c.Teams.Values.Where(t => !t.IsHuman && t.Division == 1).OrderBy(t => t.Id))
                foreach (var theirs in t.Roster)
                {
                    var q = Trades.Quote(Ctx, c, mine, theirs);
                    if (q.Problem is null && t.Roster.Count > 5) return (mine, theirs, q);
                }
        return null;
    }

    [Fact]
    public void Troca_PagandoADiferencaOsJogadoresTrocamDeTimeComOsContratos()
    {
        var c = f.NewCareer(6);
        c.Week = 1;
        var human = c.HumanTeam;
        var found = FindTrade(c);
        Assert.NotNull(found);
        var (mine, theirs, q) = found.Value;
        var owner = c.TeamOf(theirs)!;
        var mySalary = c.Contracts[mine].WeeklySalary;
        var theirSalary = c.Contracts[theirs].WeeklySalary;
        Assert.True(Math.Abs(q.TheirValue - q.MyValueForThem - q.MinCash) <= 1000);

        // Menos que o pedido: recusa, nada muda.
        var low = Trades.Make(Ctx, c, new TradeOffer(mine, theirs, q.MinCash - 5000));
        Assert.False(low.Accepted);
        Assert.Contains(mine, human.Roster);

        var cash = human.Cash;
        var ownerCash = owner.Cash;
        var r = Trades.Make(Ctx, c, new TradeOffer(mine, theirs, q.MinCash));
        Assert.True(r.Accepted, r.Reason);
        Assert.Contains(theirs, human.Roster);
        Assert.Contains(mine, owner.Roster);
        Assert.DoesNotContain(mine, human.Roster);
        Assert.Equal(human.Id, c.Contracts[theirs].TeamId);
        Assert.Equal(owner.Id, c.Contracts[mine].TeamId);
        Assert.Equal(theirSalary, c.Contracts[theirs].WeeklySalary);
        Assert.Equal(mySalary, c.Contracts[mine].WeeklySalary);
        Assert.Equal(cash - q.MinCash, human.Cash, 1);
        Assert.Equal(ownerCash + q.MinCash, owner.Cash, 1);
        Assert.Contains(c.Inbox, m => m.Title.StartsWith("Troca:"));
    }

    [Fact]
    public void Troca_ForaDaJanelaOuSemLugarNoOutroTimeNaoRola()
    {
        var c = f.NewCareer(6);
        c.Week = 1;
        var (mine, theirs, _) = FindTrade(c)!.Value;
        c.Week = 5;
        Assert.Equal("Fora da janela de transferências.", Trades.Quote(Ctx, c, mine, theirs).Problem);
        Assert.False(Trades.Make(Ctx, c, new TradeOffer(mine, theirs, 10_000_000)).Accepted);

        // Jogador muito pior que o titular deles na posição: dinheiro não resolve.
        c.Week = 1;
        var weak = c.HumanTeam.Roster.OrderBy(id => Ctx.Overall(c.Players[id], c.Players[id].Position)).First();
        var strongTeam = c.Teams.Values.Where(t => !t.IsHuman && t.Division == 1).OrderByDescending(t => Economy.TeamStrength(Ctx, c, t)).First();
        var pos = c.Players[weak].Position;
        var target = strongTeam.Roster.First(id => c.Players[id].Position != pos);
        var weakQ = Trades.Quote(Ctx, c, weak, target);
        Assert.NotNull(weakQ.Problem);
        Assert.Contains("não tem lugar", weakQ.Problem);

        // O jogador que chega também decide: clube com muito menos prestígio, mantendo o salário dele, ele recusa
        // (mercenário só olha o salário).
        var owner = c.TeamOf(theirs)!;
        var prestige = c.HumanTeam.Prestige;
        c.HumanTeam.Prestige = owner.Prestige - 60;
        var refused = Trades.Quote(Ctx, c, mine, theirs).Problem;
        if (c.Players[theirs].Has(DotaManager.Domain.Players.Trait.Mercenario)) Assert.Null(refused);
        else Assert.Contains("recusa a troca", refused);
        c.HumanTeam.Prestige = prestige;

        // Só jogador do próprio elenco por jogador de outro time.
        Assert.NotNull(Trades.Quote(Ctx, c, theirs, mine).Problem);
    }

    private ReceivedOffer PlantOffer(CareerState c, int playerId, double fee)
    {
        var buyer = c.Teams.Values.Where(t => !t.IsHuman && t.Roster.Count < 7).OrderByDescending(t => t.Cash).First();
        var o = new ReceivedOffer
        {
            Id = c.NextOfferId++, PlayerId = playerId, FromTeamId = buyer.Id, Fee = fee, Salary = 5000,
            Season = c.Season, Week = c.Week, ExpiresWeek = c.Week, Status = OfferStatus.Pendente,
        };
        c.ReceivedOffers.Add(o);
        return o;
    }

    [Fact]
    public void PropostaRecebida_VenderTransfereOJogadorEPagaATaxa()
    {
        var c = f.NewCareer();
        c.Week = 1;
        var human = c.HumanTeam;
        Assert.True(human.Roster.Count > 5);
        var pid = human.Starters[2];
        var o = PlantOffer(c, pid, 120_000);
        var cash = human.Cash;
        var r = new CareerService(Ctx).AcceptReceivedOffer(c, o.Id);
        Assert.True(r.Ok, r.Message);
        Assert.DoesNotContain(pid, human.Roster);
        Assert.Contains(pid, c.Teams[o.FromTeamId].Roster);
        Assert.Equal(cash + 120_000, human.Cash, 3);
        Assert.Equal(OfferStatus.Aceita, o.Status);
        Assert.DoesNotContain(pid, human.Starters);
    }

    [Fact]
    public void PropostaRecebida_ElencoMinimoBloqueiaERecusarDerrubaMoralDeQuemQueriaSair()
    {
        var c = f.NewCareer();
        c.Week = 1;
        var human = c.HumanTeam;
        var s = new CareerService(Ctx);
        while (human.Roster.Count > 5) AiManager.Release(Ctx, c, human, c.Players[human.Roster.First(id => !human.Starters.Contains(id))]);
        var p = c.Players[human.Starters[0]];
        var o = PlantOffer(c, p.Id, 80_000);
        Assert.Contains("menos de 5", s.AcceptReceivedOffer(c, o.Id).Message);

        p.Morale = 20;
        var r = s.RejectReceivedOffer(c, o.Id);
        Assert.True(r.Ok);
        Assert.Equal(20 + Ctx.Config.Office.RejectUnhappyMorale, p.Morale);
        Assert.Equal(OfferStatus.Recusada, o.Status);
        Assert.False(s.AcceptReceivedOffer(c, o.Id).Ok);
    }

    [Fact]
    public void Coach_MercadoDaTemporadaEContratacaoCobraLuvasERescisao()
    {
        var c = f.NewCareer();
        var s = new CareerService(Ctx);
        var market = s.CoachMarket(c);
        Assert.Equal(Ctx.Config.Office.CoachMarketSize, market.Count);
        Assert.Equal(market.OrderBy(k => k.WeeklySalary).Select(k => k.Name), market.Select(k => k.Name));
        Assert.Same(market, s.CoachMarket(c)); // mesma temporada, mesmo mercado

        var team = c.HumanTeam;
        var old = team.Coach!;
        var best = market[^1];
        var cost = s.CoachHireCost(c, best);
        Assert.Equal(best.WeeklySalary * 4 + old.WeeklySalary * 4, cost);
        team.Cash = cost - 1;
        Assert.False(s.HireCoach(c, market.Count - 1).Ok);
        team.Cash = cost + 1000;
        Assert.True(s.HireCoach(c, market.Count - 1).Ok);
        Assert.Same(best, team.Coach);
        Assert.Equal(1000, team.Cash, 3);
        Assert.Contains(old, s.CoachMarket(c));
        Assert.DoesNotContain(best, s.CoachMarket(c));
    }

    [Fact]
    public void Patrocinio_TresPropostasEFixoIgualAoPatrocinioAtual()
    {
        var c = f.NewCareer();
        var offers = c.SponsorOffers;
        Assert.Equal(3, offers.Count);
        var fixedDeal = offers.Single(o => o.Goal is null);
        Assert.Equal(c.HumanTeam.WeeklySponsor, fixedDeal.Weekly);
        Assert.All(offers.Where(o => o.Goal is not null), o => Assert.True(o.Weekly < fixedDeal.Weekly && o.Bonus > 0));
        Assert.Equal(c.Goal, offers.Single(o => o.Id % 10 == 1).Goal);
        Assert.True(Sponsors.ChoicePending(Ctx, c));
        Assert.Equal(3, offers.Select(o => o.Name).Distinct().Count());
    }

    [Fact]
    public void Patrocinio_EscolhaMudaOSemanalEMetaCumpridaPagaBonus()
    {
        var c = f.NewCareer();
        var s = new CareerService(Ctx);
        var ambitious = c.SponsorOffers.Single(o => o.Id % 10 == 2);
        Assert.True(s.ChooseSponsor(c, ambitious.Id).Ok);
        Assert.Equal(ambitious.Weekly, c.HumanTeam.WeeklySponsor);
        Assert.False(s.ChooseSponsor(c, c.SponsorOffers[0].Id).Ok);

        c.TiPlacement[c.HumanTeamId] = 1; // campeão do TI cumpre qualquer meta
        var cash = c.HumanTeam.Cash;
        Sponsors.Settle(Ctx, c);
        Assert.Equal(cash + ambitious.Bonus, c.HumanTeam.Cash, 3);
        Assert.True(ambitious.Paid);
        Sponsors.Settle(Ctx, c); // não paga duas vezes
        Assert.Equal(cash + ambitious.Bonus, c.HumanTeam.Cash, 3);
    }

    [Fact]
    public void Patrocinio_SemEscolhaAteOPrazoFicaOFixo()
    {
        var c = f.NewCareer();
        c.Week = Ctx.Config.Office.SponsorDeadlineWeek;
        Sponsors.Deadline(Ctx, c);
        Assert.NotNull(c.Sponsor);
        Assert.Null(c.Sponsor!.Goal);
        c.Week++;
        Assert.False(Sponsors.ChoicePending(Ctx, c));
        Assert.False(Sponsors.Choose(Ctx, c, c.SponsorOffers[2].Id).Accepted);
        c.Sponsor = null;
        Assert.Contains("prazo", Sponsors.Choose(Ctx, c, c.SponsorOffers[2].Id).Reason);
    }

    [Fact]
    public void Scouting_FaixaDePotencialEstreitaComAsSemanasESempreContemOValorReal()
    {
        var c = f.NewCareer();
        var outsider = c.Players.Values.First(p => c.TeamOf(p.Id) is not { IsHuman: true } && p.Potential is > 5 and < 16);
        var own = c.Players[c.HumanTeam.Starters[0]];
        Assert.Equal(6, Width(outsider));
        Assert.Equal(2, Width(own));
        var widths = new List<int>();
        for (var w = 0; w <= 16; w += 4)
        {
            c.ScoutWeeks[outsider.Id] = w;
            widths.Add(Width(outsider));
            foreach (var p in c.Players.Values)
            {
                c.ScoutWeeks[p.Id] = w;
                var (min, max) = Scouting.PotentialRange(Ctx, c, p);
                Assert.InRange((int)Math.Round(p.Potential), min, max);
            }
        }
        Assert.Equal([6, 4, 2, 0, 0], widths);

        int Width(Player p) { var (a, b) = Scouting.PotentialRange(Ctx, c, p); return b - a; }
    }

    [Fact]
    public void Scouting_ObservadosERelatorioDoAdversarioComPicksEBans()
    {
        var c = f.NewCareer(11);
        var s = new CareerService(Ctx);
        var target = c.FreeAgents.First();
        Assert.True(s.Watch(c, target.Id, true).Ok);
        Assert.False(s.Watch(c, c.HumanTeam.Starters[0], true).Ok);

        while (c.Week < 6) CareerEngine.AdvanceWeek(Ctx, c, new AdvanceOptions { NarrateHuman = false });
        Assert.Equal(5, c.ScoutWeeks[target.Id]);
        var played = c.Fixtures.Where(x => x.Played).SelectMany(x => x.Games).ToList();
        Assert.NotEmpty(played);
        Assert.All(played, g => { Assert.Equal(5, g.PicksA!.Length); Assert.Equal(5, g.PicksB!.Length); Assert.NotEmpty(g.BansA!); });

        c.HumanTeam.Training = TrainingPlan.Of((TrainingType.Descanso, 10));
        Assert.Null(s.ScoutReport(c, null).Report);
        c.HumanTeam.Training = TrainingPlan.Of((TrainingType.Descanso, 9), (TrainingType.Scouting, 1));
        var (report, message) = s.ScoutReport(c, null);
        Assert.NotNull(report);
        Assert.Equal(Scouting.NextOpponent(c), report!.TeamId);
        Assert.True(report.GamesAnalysed > 0, message);
        Assert.Equal(report.GamesAnalysed * 5, report.TopPicks.Sum(h => h.Count) + Rest(report));
        Assert.Equal(5, report.Lineup.Count);

        int Rest(ScoutReport r) =>
            c.Fixtures.Where(x => x.TeamA == r.TeamId || x.TeamB == r.TeamId).SelectMany(x => x.Games.Select(g => x.TeamA == r.TeamId ? g.PicksA! : g.PicksB!))
                .SelectMany(h => h).Count(h => r.TopPicks.All(t => t.HeroId != h));
    }

    [Fact]
    public void Scrim_TeamplayMetaDominioDoHeroiPrincipalEFadiga()
    {
        var c = f.NewCareer();
        var team = c.HumanTeam;
        Assert.True(new CareerService(Ctx).SetTrainingPlan(c, TrainingPlan.Of((TrainingType.Scrim, 2), (TrainingType.Descanso, 8))).Ok);
        team.Teamplay = 50;
        team.MetaFamiliarity = 50;
        var starter = c.Players[team.Starters[0]];
        starter.Fatigue = 0;
        var main = starter.HeroPool.MaxBy(h => h.Mastery)!;
        foreach (var h in starter.HeroPool) h.Mastery = 40;
        main.Mastery = 50;
        var decision = starter.Attributes[DotaManager.Domain.Players.Attribute.DecisionMaking];
        var week = new WeekState();

        WeeklyCare.Train(Ctx, c, team, new SeededRandom(1), week);

        var t = Ctx.Config.Training;
        Assert.Equal(50 + 2 * t.ScrimTeamplayPerSlot, team.Teamplay, 6);
        Assert.Equal(50 + 2 * t.ScrimFamiliarityPerSlot, team.MetaFamiliarity, 6);
        Assert.Equal(50 + 2 * t.ScrimMasteryPerSlot, main.Mastery, 6);
        Assert.Contains(WeekState.Key(starter.Id, main.HeroId), week.TrainedHeroes);
        Assert.True(starter.Attributes[DotaManager.Domain.Players.Attribute.DecisionMaking] >= decision);
        // 2 slots de scrim (+5 cada) e 8 de descanso (−15 cada): fadiga no piso.
        Assert.Equal(0, starter.Fatigue);
    }

    [Fact]
    public void ManagerHumano_SemanaSemPilotoGeraPropostasSoNasJanelas()
    {
        var c = f.NewCareer(4);
        while (c.Season == 1 && c.Week < 12) CareerEngine.AdvanceWeek(Ctx, c, new AdvanceOptions { NarrateHuman = false });
        var windows = Ctx.Config.Calendar.TransferWindows;
        Assert.All(c.ReceivedOffers, o => Assert.Contains(o.Week, windows));
        Assert.All(c.ReceivedOffers.Where(o => o.ExpiresWeek < c.Week), o => Assert.NotEqual(OfferStatus.Pendente, o.Status));
        Assert.NotNull(c.Sponsor); // passou do prazo: ficou o fixo
    }
}
