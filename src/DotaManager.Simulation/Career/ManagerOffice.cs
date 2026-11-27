using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>Renovação de contrato pelo manager humano (seção 8.2).</summary>
public static class Renewal
{
    /// <summary>Contratos do time que acabam nesta temporada (podem ser renovados).</summary>
    public static IEnumerable<Contract> Expiring(CareerState c, Team team) =>
        team.Roster.Where(c.Contracts.ContainsKey).Select(id => c.Contracts[id]).Where(k => k.EndSeason <= c.Season);

    /// <summary>Salário mínimo que o jogador aceita para renovar (ou null se não quer renovar).</summary>
    public static double? MinimumSalary(CareerContext ctx, Player p, ContractRole role)
    {
        var o = ctx.Config.Office;
        var w = ctx.Config.Wellbeing;
        if (p.Morale < w.RefuseRenewBelow) return null;
        if (p.Has(Trait.EgoAlto) && role == ContractRole.Reserva) return null;
        var demand = Economy.SalaryDemand(ctx, p);
        if (p.Has(Trait.Mercenario)) return demand;
        var ratio = p.Morale >= o.RenewHappyMorale ? o.RenewHappyRatio : p.Morale < w.TransferRequestBelow ? o.RenewUnhappyRatio : 1.0;
        if (role == ContractRole.Titular) ratio -= o.RenewStarterDiscount;
        return Economy.RoundTo(demand * ratio, 10);
    }

    /// <summary>Renova por 1 a 3 temporadas a partir da próxima. Só no último ano do contrato.</summary>
    public static OfferResult Renew(CareerContext ctx, CareerState c, Team team, int playerId, double salary, int seasons, ContractRole role)
    {
        if (!team.Roster.Contains(playerId) || !c.Contracts.TryGetValue(playerId, out var k) || !c.Players.TryGetValue(playerId, out var p))
            return new(false, "Jogador não está no elenco.");
        if (k.EndSeason > c.Season) return new(false, $"O contrato vai até a temporada {k.EndSeason}: renovação só no último ano.");
        if (seasons is < 1 or > 3) return new(false, "Renovação de 1 a 3 temporadas.");
        if (salary <= 0) return new(false, "Salário inválido.");
        var min = MinimumSalary(ctx, p, role);
        if (min is null)
            return new(false, p.Morale < ctx.Config.Wellbeing.RefuseRenewBelow
                ? $"{p.Nick} está insatisfeito (moral {p.Morale:0}) e não quer renovar."
                : $"{p.Nick} tem ego alto: não renova como reserva.");
        if (salary < min) return new(false, $"{p.Nick} quer pelo menos US$ {min:N0}/semana.");

        k.WeeklySalary = salary;
        k.EndSeason = c.Season + seasons;
        k.PromisedRole = role;
        k.WeeksRoleBroken = 0;
        k.Origin = "renovação";
        c.Message(InboxKind.Contrato, $"{p.Nick} renovou", $"Até a temporada {k.EndSeason}, US$ {salary:N0}/semana ({role}).");
        return new(true, $"{p.Nick} renovou até a temporada {k.EndSeason}.");
    }

    /// <summary>Aviso na inbox dos contratos que acabam (semana de aviso e abertura da off-season).</summary>
    public static void Warn(CareerContext ctx, CareerState c)
    {
        var o = ctx.Config.Office;
        if (c.Week != o.RenewalWarningWeek && c.Week != ctx.Config.Calendar.OffSeasonStart) return;
        var expiring = Expiring(c, c.HumanTeam).Select(k => c.Players[k.PlayerId].Nick).ToList();
        if (expiring.Count == 0) return;
        c.Message(InboxKind.Contrato, $"{expiring.Count} contrato(s) acabam nesta temporada",
            $"{string.Join(", ", expiring)}. Renove pelo Elenco até a semana {ctx.Config.Calendar.SeasonWeeks}; senão viram agentes livres.");
    }
}

/// <summary>Propostas da IA pelos jogadores do time humano (seção 8.1): aceitar ou recusar no Mercado.</summary>
public static class IncomingOffers
{
    public static IEnumerable<ReceivedOffer> Pending(CareerState c) =>
        c.ReceivedOffers.Where(o => o.Status == OfferStatus.Pendente && o.Season == c.Season && o.ExpiresWeek >= c.Week);

    /// <summary>Vence as antigas e, se a semana que começa é de janela, talvez chegue uma proposta nova.</summary>
    public static void Generate(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        var o = ctx.Config.Office;
        var e = ctx.Config.Economy;
        foreach (var old in c.ReceivedOffers.Where(x => x.Status == OfferStatus.Pendente && (x.Season != c.Season || x.ExpiresWeek < c.Week)))
            old.Status = OfferStatus.Expirada;
        // Histórico curto: a carreira salva não cresce sem fim.
        c.ReceivedOffers.RemoveAll(x => x.Season < c.Season - 1);

        if (!ctx.Config.Calendar.TransferWindows.Contains(c.Week) || c.Fired) return;
        var human = c.HumanTeam;
        // Postos à venda primeiro, com RNG próprio: não mexe no sorteio da proposta espontânea abaixo.
        c.ForSale.RemoveWhere(id => !human.Roster.Contains(id));
        foreach (var id in c.ForSale.Order().ToList()) FindBuyers(ctx, c, c.Players[id]);
        if (human.Roster.Count <= e.RosterMin) return;
        var unhappy = human.Roster.Any(id => c.Players.TryGetValue(id, out var p) && p.Morale < ctx.Config.Wellbeing.TransferRequestBelow);
        if (rng.NextDouble() >= o.IncomingOfferChance + (unhappy ? o.IncomingOfferUnhappyBonus : 0)) return;

        var candidates = new List<(Player P, Team Buyer, double Gain)>();
        foreach (var id in human.Roster)
        {
            if (!c.Players.TryGetValue(id, out var p) || c.Unavailable.ContainsKey(id)) continue;
            if (Pending(c).Any(x => x.PlayerId == id)) continue;
            foreach (var t in c.Teams.Values.Where(t => !t.IsHuman && t.Roster.Count < e.RosterMax).OrderBy(t => t.Id))
            {
                var starter = t.Starters[p.Position - 1];
                var current = starter >= 0 && c.Players.TryGetValue(starter, out var s) ? ctx.Overall(s, p.Position) : 0;
                var gain = ctx.Overall(p, p.Position) - current;
                if (gain < o.IncomingOfferMinGain) continue;
                var (fee, salary) = Terms(ctx, c, p, 1.0);
                if (!Affordable(ctx, c, t, fee, salary)) continue;
                candidates.Add((p, t, gain));
            }
        }
        if (candidates.Count == 0) return;
        // Os 3 melhores pares, um sorteado: nem sempre o mesmo time leva o mesmo jogador.
        var pick = candidates.OrderByDescending(x => x.Gain).Take(3).ToList()[rng.Next(0, Math.Min(3, candidates.Count))];
        var factor = o.IncomingOfferFeeMin + (o.IncomingOfferFeeMax - o.IncomingOfferFeeMin) * rng.NextDouble();
        var terms = Terms(ctx, c, pick.P, factor);
        if (!Affordable(ctx, c, pick.Buyer, terms.Fee, terms.Salary)) terms = Terms(ctx, c, pick.P, 1.0);
        var offer = new ReceivedOffer
        {
            Id = c.NextOfferId++, PlayerId = pick.P.Id, FromTeamId = pick.Buyer.Id, Fee = terms.Fee, Salary = terms.Salary,
            Season = c.Season, Week = c.Week, ExpiresWeek = c.Week, Status = OfferStatus.Pendente,
        };
        c.ReceivedOffers.Add(offer);
        c.Message(InboxKind.Transferencia, $"Proposta por {pick.P.Nick}: US$ {offer.Fee:N0}",
            $"{pick.Buyer.Name} quer {pick.P.Nick} e oferece US$ {offer.Fee:N0} (salário dele lá: US$ {offer.Salary:N0}/semana). " +
            "Responda no Mercado antes de avançar a semana.");
    }

    /// <summary>Põe à venda (ou tira). Na janela, os interessados respondem na hora; fora dela, na próxima janela.</summary>
    public static OfferResult ListForSale(CareerContext ctx, CareerState c, int playerId, bool list)
    {
        var human = c.HumanTeam;
        if (!human.Roster.Contains(playerId) || !c.Players.TryGetValue(playerId, out var p)) return new(false, "Jogador não está no elenco.");
        if (!list)
        {
            c.ForSale.Remove(playerId);
            return new(true, $"{p.Nick} saiu da lista de venda. Propostas já recebidas continuam valendo esta semana.");
        }
        c.ForSale.Add(playerId);
        var windows = ctx.Config.Calendar.TransferWindows;
        if (!windows.Contains(c.Week))
        {
            var next = windows.Where(w => w > c.Week).DefaultIfEmpty(windows.Min()).First();
            return new(true, $"{p.Nick} está à venda. A janela está fechada: os interessados fazem propostas na semana {next}{(next < c.Week ? " da próxima temporada" : "")}.");
        }
        var n = FindBuyers(ctx, c, p);
        return n > 0
            ? new(true, $"{p.Nick} está à venda: {n} proposta(s) chegaram. Responda no Mercado antes de avançar a semana.")
            : new(true, $"{p.Nick} está à venda, mas nenhum time com caixa e vaga se interessou agora. Ele segue na lista para a próxima janela.");
    }

    /// <summary>Times da IA com vaga, caixa e uso para o jogador fazem até SaleMaxOffers propostas, válidas nesta semana.</summary>
    private static int FindBuyers(CareerContext ctx, CareerState c, Player p)
    {
        var o = ctx.Config.Office;
        var e = ctx.Config.Economy;
        if (Pending(c).Any(x => x.PlayerId == p.Id) || c.Unavailable.ContainsKey(p.Id)) return 0;
        var rng = new SeededRandom(unchecked(c.Seed * 31 + c.Season * 1009 + c.Week * 131 + p.Id * 7919));
        var buyers = new List<(Team Team, double Gain)>();
        foreach (var t in c.Teams.Values.Where(t => !t.IsHuman && t.Roster.Count < e.RosterMax).OrderBy(t => t.Id))
        {
            var starter = t.Starters[p.Position - 1];
            var current = starter >= 0 && c.Players.TryGetValue(starter, out var s) ? ctx.Overall(s, p.Position) : 0;
            var gain = ctx.Overall(p, p.Position) - current;
            if (gain >= o.SaleMinGain) buyers.Add((t, gain));
        }
        var made = 0;
        foreach (var (t, gain) in buyers.OrderByDescending(x => x.Gain))
        {
            if (made >= o.SaleMaxOffers) break;
            // Quem mais precisa do jogador paga mais.
            var need = Math.Clamp((gain - o.SaleMinGain) / 10, 0, 1);
            var factor = o.SaleFeeMin + (o.SaleFeeMax - o.SaleFeeMin) * (0.5 * need + 0.5 * rng.NextDouble());
            var (fee, salary) = Terms(ctx, c, p, factor);
            if (!Affordable(ctx, c, t, fee, salary)) continue;
            c.ReceivedOffers.Add(new ReceivedOffer
            {
                Id = c.NextOfferId++, PlayerId = p.Id, FromTeamId = t.Id, Fee = fee, Salary = salary,
                Season = c.Season, Week = c.Week, ExpiresWeek = c.Week, Status = OfferStatus.Pendente,
            });
            made++;
        }
        if (made > 0)
            c.Message(InboxKind.Transferencia, $"{made} proposta(s) por {p.Nick}",
                $"{p.Nick} está à venda e {made} time(s) fizeram proposta. Valem só esta semana: responda no Mercado antes de avançar.");
        return made;
    }

    private static (double Fee, double Salary) Terms(CareerContext ctx, CareerState c, Player p, double factor)
    {
        var o = ctx.Config.Office;
        var unhappy = p.Morale < ctx.Config.Wellbeing.TransferRequestBelow;
        var fee = Economy.RoundTo(Economy.MarketValue(ctx, p) * factor * (unhappy ? o.IncomingOfferUnhappyFee : 1), 1000);
        var current = c.Contracts.TryGetValue(p.Id, out var k) ? k.WeeklySalary : 0;
        var salary = Math.Max(Economy.SalaryDemand(ctx, p), Economy.RoundTo(current * 1.1, 10));
        return (fee, salary);
    }

    private static bool Affordable(CareerContext ctx, CareerState c, Team t, double fee, double salary) =>
        t.Cash - fee > ctx.Config.Ai.CashBufferWeeks * t.WeeklySponsor
        && Economy.WeeklyExpenses(c, t) + salary <= Economy.WeeklyBudget(ctx, c, t);

    public static OfferResult Accept(CareerContext ctx, CareerState c, int offerId)
    {
        var offer = Pending(c).FirstOrDefault(x => x.Id == offerId);
        if (offer is null) return new(false, "Proposta não existe ou já venceu.");
        var human = c.HumanTeam;
        if (!human.Roster.Contains(offer.PlayerId) || !c.Players.TryGetValue(offer.PlayerId, out var p))
            return new(false, "O jogador não está mais no elenco.");
        if (!ctx.Config.Calendar.TransferWindows.Contains(c.Week)) return new(false, "A janela de transferências fechou.");
        if (human.Roster.Count <= ctx.Config.Economy.RosterMin)
            return new(false, $"O elenco não pode ficar com menos de {ctx.Config.Economy.RosterMin}: contrate antes de vender.");
        if (!c.Teams.TryGetValue(offer.FromTeamId, out var buyer) || buyer.Cash < offer.Fee || buyer.Roster.Count >= ctx.Config.Economy.RosterMax)
        {
            offer.Status = OfferStatus.Expirada;
            return new(false, "O comprador desistiu (sem caixa ou sem vaga).");
        }
        AiManager.Buy(ctx, c, buyer, p, offer.Fee, offer.Salary, new SeededRandom(unchecked(c.Seed + c.Week * 131 + offer.Id)));
        offer.Status = OfferStatus.Aceita;
        c.ForSale.Remove(p.Id);
        foreach (var other in Pending(c).Where(x => x.PlayerId == p.Id)) other.Status = OfferStatus.Expirada;
        return new(true, $"{p.Nick} vendido para {buyer.Name} por US$ {offer.Fee:N0}.");
    }

    public static OfferResult Reject(CareerContext ctx, CareerState c, int offerId)
    {
        var offer = Pending(c).FirstOrDefault(x => x.Id == offerId);
        if (offer is null) return new(false, "Proposta não existe ou já venceu.");
        offer.Status = OfferStatus.Recusada;
        if (c.Players.TryGetValue(offer.PlayerId, out var p) && p.Morale < ctx.Config.Wellbeing.TransferRequestBelow)
        {
            p.Morale = Math.Clamp(p.Morale + ctx.Config.Office.RejectUnhappyMorale, 0, 100);
            return new(true, $"Proposta recusada. {p.Nick} queria sair: moral {ctx.Config.Office.RejectUnhappyMorale:0}.");
        }
        return new(true, "Proposta recusada.");
    }
}

/// <summary>Mercado de coaches (seção 8.4): renovado a cada temporada.</summary>
public static class CoachOffice
{
    public static List<Coach> Market(CareerContext ctx, CareerState c)
    {
        if (c.CoachMarketSeason == c.Season) return c.CoachMarket;
        var e = ctx.Config.Economy;
        var rng = new SeededRandom(unchecked(c.Seed * 7_919 + c.Season * 104_729));
        var names = ctx.Names.Regions.TryGetValue(c.HumanTeam.Region, out var n) ? n : ctx.Names.Regions.Values.First();
        c.CoachMarket = Enumerable.Range(0, ctx.Config.Office.CoachMarketSize).Select(i =>
        {
            // Faixas espalhadas: sempre há um barato, alguns médios e um caro.
            var q = Math.Clamp(5 + 13.0 * i / Math.Max(1, ctx.Config.Office.CoachMarketSize - 1) + rng.NextGaussian(0, 1.2), 4, 19);
            return new Coach
            {
                Name = $"{names.FirstNames[rng.Next(0, names.FirstNames.Length)]} {names.LastNames[rng.Next(0, names.LastNames.Length)]}",
                Quality = Math.Round(q, 1),
                Draft = Math.Round(Math.Clamp(q + rng.NextGaussian(0, 2.5), 3, 20), 1),
                PeopleManagement = Math.Round(Math.Clamp(10 + rng.NextGaussian(0, 3.5), 3, 20), 1),
                WeeklySalary = Economy.RoundTo(e.CoachSalaryMin + (e.CoachSalaryMax - e.CoachSalaryMin) * (q - 4) / 15, 100),
            };
        }).OrderBy(x => x.WeeklySalary).ToList();
        c.CoachMarketSeason = c.Season;
        return c.CoachMarket;
    }

    public static double HireCost(CareerContext ctx, Team team, Coach coach) =>
        coach.WeeklySalary * ctx.Config.Office.CoachSigningWeeks + (team.Coach?.WeeklySalary ?? 0) * ctx.Config.Office.CoachSeveranceWeeks;

    public static OfferResult Hire(CareerContext ctx, CareerState c, int index)
    {
        var market = Market(ctx, c);
        if (index < 0 || index >= market.Count) return new(false, "Coach não está disponível.");
        var team = c.HumanTeam;
        var coach = market[index];
        var cost = HireCost(ctx, team, coach);
        if (team.Cash < cost) return new(false, $"Caixa insuficiente: a troca custa US$ {cost:N0}.");
        Economy.Post(c, team, "Luvas do coach", -coach.WeeklySalary * ctx.Config.Office.CoachSigningWeeks);
        if (team.Coach is { } old)
        {
            Economy.Post(c, team, "Rescisão do coach", -old.WeeklySalary * ctx.Config.Office.CoachSeveranceWeeks);
            market.Add(old);
        }
        market.Remove(coach);
        team.Coach = coach;
        c.Message(InboxKind.Geral, $"Novo coach: {coach.Name}",
            $"Qualidade {coach.Quality:0.#}, draft {coach.Draft:0.#}, gestão {coach.PeopleManagement:0.#}; US$ {coach.WeeklySalary:N0}/semana.");
        return new(true, $"{coach.Name} contratado (custo da troca US$ {cost:N0}).");
    }
}

/// <summary>Patrocínio com meta e bônus (seção 8.5): o manager escolhe um dos contratos no começo da temporada.</summary>
public static class Sponsors
{
    /// <summary>Três propostas para a temporada atual: fixo, equilibrado e agressivo.</summary>
    public static void Offer(CareerContext ctx, CareerState c)
    {
        var o = ctx.Config.Office;
        var weeks = ctx.Config.Calendar.SeasonWeeks;
        var team = c.HumanTeam;
        var fixedWeekly = Economy.Sponsor(ctx, team.Prestige);
        var rng = new SeededRandom(unchecked(c.Seed * 31 + c.Season * 8_191));
        var names = o.SponsorNames.OrderBy(_ => rng.NextDouble()).Take(3).ToArray();
        var ambitiousGoal = c.Goal == SeasonGoal.SubirDeDivisao ? SeasonGoal.SubirDeDivisao : (SeasonGoal)Math.Min((int)c.Goal + 1, (int)SeasonGoal.VencerTi);
        SponsorDeal Deal(int i, double share, SeasonGoal? goal, double multiplier)
        {
            var weekly = Economy.RoundTo(fixedWeekly * share, 100);
            return new SponsorDeal
            {
                Id = c.Season * 10 + i, Name = names[i % names.Length], Weekly = weekly, Goal = goal, Season = c.Season,
                Bonus = goal is null ? 0 : Economy.RoundTo((fixedWeekly - weekly) * weeks * multiplier, 1000),
            };
        }
        c.SponsorOffers =
        [
            Deal(0, 1.0, null, 0),
            Deal(1, o.SponsorBalancedShare, c.Goal, o.SponsorBalancedBonus),
            Deal(2, o.SponsorAmbitiousShare, ambitiousGoal, o.SponsorAmbitiousBonus),
        ];
        c.Sponsor = null;
        c.Message(InboxKind.Patrocinio, "Propostas de patrocínio",
            $"Três patrocinadores querem o time nesta temporada. Escolha no Clube até a semana {o.SponsorDeadlineWeek}; senão fica o contrato fixo.");
    }

    public static bool ChoicePending(CareerContext ctx, CareerState c) =>
        c.Sponsor?.Season != c.Season && c.SponsorOffers.Any(s => s.Season == c.Season) && c.Week <= ctx.Config.Office.SponsorDeadlineWeek;

    public static OfferResult Choose(CareerContext ctx, CareerState c, int dealId)
    {
        if (c.Sponsor?.Season == c.Season) return new(false, $"Patrocinador da temporada já escolhido: {c.Sponsor.Name}.");
        if (c.Week > ctx.Config.Office.SponsorDeadlineWeek) return new(false, "O prazo para escolher o patrocinador acabou.");
        var deal = c.SponsorOffers.FirstOrDefault(s => s.Id == dealId && s.Season == c.Season);
        if (deal is null) return new(false, "Proposta de patrocínio não existe.");
        c.Sponsor = deal;
        c.HumanTeam.WeeklySponsor = deal.Weekly;
        var goal = deal.Goal is { } g ? $" Bônus de US$ {deal.Bonus:N0} se {Board.Describe(g)}." : "";
        c.Message(InboxKind.Patrocinio, $"Patrocínio fechado: {deal.Name}", $"US$ {deal.Weekly:N0}/semana.{goal}");
        return new(true, $"Contrato com {deal.Name} assinado.");
    }

    /// <summary>Fim do prazo sem escolha: fica o fixo (o patrocínio semanal já é o dele).</summary>
    public static void Deadline(CareerContext ctx, CareerState c)
    {
        if (c.Week != ctx.Config.Office.SponsorDeadlineWeek || c.Sponsor?.Season == c.Season) return;
        var fixedDeal = c.SponsorOffers.FirstOrDefault(s => s.Season == c.Season && s.Goal is null);
        if (fixedDeal is not null) Choose(ctx, c, fixedDeal.Id);
    }

    /// <summary>Fim da temporada: paga o bônus se a meta do contrato foi cumprida.</summary>
    public static void Settle(CareerContext ctx, CareerState c)
    {
        if (c.Sponsor is not { Goal: { } goal } deal || deal.Season != c.Season || deal.Paid) return;
        if (Board.Met(c, goal))
        {
            deal.Paid = true;
            Economy.Post(c, c.HumanTeam, "Bônus de patrocínio", deal.Bonus);
            c.Message(InboxKind.Patrocinio, $"{deal.Name} paga o bônus: US$ {deal.Bonus:N0}", $"Meta cumprida: {Board.Describe(goal)}.");
        }
        else c.Message(InboxKind.Patrocinio, $"{deal.Name}: meta não cumprida", $"Sem bônus ({Board.Describe(goal)}).");
    }
}

public sealed record ScoutHero(int HeroId, int Count, int Wins);

public sealed record ScoutReport(
    int TeamId, string StyleLabel, double Strength, int SeriesWins, int SeriesLosses, int GamesAnalysed,
    IReadOnlyList<ScoutHero> TopPicks, IReadOnlyList<ScoutHero> TopBans, IReadOnlyList<int> Lineup);

/// <summary>Scouting (seção 5.5): faixa de potencial que estreita com observação e relatório do adversário.</summary>
public static class Scouting
{
    /// <summary>
    /// Faixa de potencial que o manager enxerga. Começa com ±3 (±1 no próprio elenco) e estreita 1 ponto a cada
    /// N semanas observadas. O centro tem um desvio fixo por jogador menor que a meia-largura, então o valor real
    /// sempre está dentro da faixa.
    /// </summary>
    public static (int Min, int Max) PotentialRange(CareerContext ctx, CareerState c, Player p)
    {
        var o = ctx.Config.Office;
        var own = c.TeamOf(p.Id)?.IsHuman == true;
        var weeks = c.ScoutWeeks.GetValueOrDefault(p.Id) + (own ? o.ScoutOwnBonusWeeks : 0);
        var half = (int)Math.Ceiling(Math.Max(0, o.ScoutHalfWidth - weeks / o.ScoutWeeksPerPoint));
        var offset = Math.Clamp(p.Id * 7 % 3 - 1, -Math.Max(0, half - 1), Math.Max(0, half - 1));
        var center = (int)Math.Round(p.Potential) + offset;
        return (Math.Clamp(center - half, 1, 20), Math.Clamp(center + half, 1, 20));
    }

    /// <summary>Fim da semana: o próprio elenco, a lista de observação e os adversários enfrentados ganham 1 semana.</summary>
    public static void Observe(CareerContext ctx, CareerState c, WeekState week)
    {
        var human = c.HumanTeam;
        var seen = new HashSet<int>(human.Roster);
        seen.UnionWith(c.ScoutWatch.Where(c.Players.ContainsKey));
        foreach (var f in week.PlayedFixtures.Select(id => c.Fixtures.FirstOrDefault(x => x.Id == id)))
        {
            if (f is null || (f.TeamA != human.Id && f.TeamB != human.Id)) continue;
            if (c.Teams.TryGetValue(f.TeamA == human.Id ? f.TeamB : f.TeamA, out var opp)) seen.UnionWith(opp.Starters.Where(id => id >= 0));
        }
        // Com o slot de scouting, a lista de observação rende em dobro.
        var bonus = human.Training.Of(TrainingType.Scouting) > 0;
        foreach (var id in seen.Where(c.Players.ContainsKey))
            c.ScoutWeeks[id] = c.ScoutWeeks.GetValueOrDefault(id) + (bonus && c.ScoutWatch.Contains(id) ? 2 : 1);
    }

    /// <summary>Remove da observação quem saiu do cenário (aposentou ou deixou o mercado).</summary>
    public static void Prune(CareerState c)
    {
        foreach (var id in c.ScoutWeeks.Keys.Where(id => !c.Players.ContainsKey(id)).ToList()) c.ScoutWeeks.Remove(id);
        c.ScoutWatch.RemoveWhere(id => !c.Players.ContainsKey(id));
    }

    public static OfferResult Watch(CareerContext ctx, CareerState c, int playerId, bool watch)
    {
        if (!c.Players.ContainsKey(playerId)) return new(false, "Jogador não existe.");
        if (!watch) { c.ScoutWatch.Remove(playerId); return new(true, "Removido da observação."); }
        if (c.HumanTeam.Roster.Contains(playerId)) return new(false, "Jogador do seu elenco já é observado.");
        if (c.ScoutWatch.Count >= ctx.Config.Office.ScoutWatchMax && !c.ScoutWatch.Contains(playerId))
            return new(false, $"O scout acompanha no máximo {ctx.Config.Office.ScoutWatchMax} jogadores.");
        c.ScoutWatch.Add(playerId);
        return new(true, "Na lista de observação: a faixa de potencial estreita a cada semana.");
    }

    /// <summary>Próximo adversário do time humano na temporada (ou null).</summary>
    public static int? NextOpponent(CareerState c)
    {
        var id = c.HumanTeamId;
        var f = c.Fixtures.Where(f => f.Season == c.Season && !f.Played && f.Week >= c.Week && (f.TeamA == id || f.TeamB == id))
            .OrderBy(f => f.Week).ThenBy(f => f.Id).FirstOrDefault();
        return f is null ? null : f.TeamA == id ? f.TeamB : f.TeamA;
    }

    /// <summary>Heróis mais pickados e banidos pelo time nas séries guardadas (temporada atual e anterior).</summary>
    public static ScoutReport Report(CareerContext ctx, CareerState c, int teamId)
    {
        var team = c.Teams[teamId];
        var picks = new Dictionary<int, (int Count, int Wins)>();
        var bans = new Dictionary<int, int>();
        var games = 0;
        var fixtures = c.Fixtures.Where(f => f.Season >= c.Season - 1 && (f.TeamA == teamId || f.TeamB == teamId)).ToList();
        foreach (var f in fixtures)
        {
            var isA = f.TeamA == teamId;
            foreach (var g in f.Games)
            {
                var myPicks = isA ? g.PicksA : g.PicksB;
                var myBans = isA ? g.BansA : g.BansB;
                if (myPicks is null) continue;
                games++;
                var won = g.Winner == teamId;
                foreach (var h in myPicks)
                {
                    var cur = picks.GetValueOrDefault(h);
                    picks[h] = (cur.Count + 1, cur.Wins + (won ? 1 : 0));
                }
                foreach (var h in myBans ?? []) bans[h] = bans.GetValueOrDefault(h) + 1;
            }
        }
        var top = ctx.Config.Office.ScoutReportTopHeroes;
        var season = fixtures.Where(f => f.Season == c.Season && f.Played).ToList();
        return new ScoutReport(
            teamId, team.StyleLabel, Math.Round(Economy.TeamStrength(ctx, c, team), 1),
            season.Count(f => f.Winner == teamId), season.Count(f => f.Loser == teamId), games,
            picks.OrderByDescending(kv => kv.Value.Count).ThenByDescending(kv => kv.Value.Wins).Take(top)
                .Select(kv => new ScoutHero(kv.Key, kv.Value.Count, kv.Value.Wins)).ToList(),
            bans.OrderByDescending(kv => kv.Value).Take(top).Select(kv => new ScoutHero(kv.Key, kv.Value, 0)).ToList(),
            team.Starters.Where(id => id >= 0 && c.Players.ContainsKey(id)).ToList());
    }
}
