using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>
/// Decisões dos times da IA (seção 8.6): escalação, treino por perfil, compras, vendas e renovações.
/// O time humano usa a mesma lógica no piloto automático (runner da Fase 3).
/// </summary>
public static class AiManager
{
    // ---------- Treino ----------

    public static TrainingPlan PlanFor(AiTrainingProfile profile, double avgFatigue)
    {
        var plan = profile switch
        {
            AiTrainingProfile.Agressivo => TrainingPlan.Of((TrainingType.LastHitMecanica, 3), (TrainingType.Laning, 2),
                (TrainingType.TeamfightDrills, 2), (TrainingType.PoolDeHeroi, 1), (TrainingType.Descanso, 2)),
            AiTrainingProfile.FocoDraft => TrainingPlan.Of((TrainingType.ReplayReview, 2), (TrainingType.TeamfightDrills, 1),
                (TrainingType.EstrategiaDraft, 3), (TrainingType.PoolDeHeroi, 2), (TrainingType.Descanso, 2)),
            _ => TrainingPlan.Of((TrainingType.LastHitMecanica, 2), (TrainingType.Laning, 1), (TrainingType.ReplayReview, 2),
                (TrainingType.TeamfightDrills, 1), (TrainingType.PoolDeHeroi, 1), (TrainingType.EstrategiaDraft, 1), (TrainingType.Descanso, 2)),
        };
        // Elenco cansado: troca treino pesado por descanso antes que vire burnout.
        if (avgFatigue > 55)
        {
            var shift = avgFatigue > 70 ? 4 : 2;
            foreach (var heavy in new[] { TrainingType.TeamfightDrills, TrainingType.LastHitMecanica, TrainingType.Laning })
            {
                var take = Math.Min(shift, plan.Of(heavy));
                if (take == 0) continue;
                plan.Slots[heavy] -= take;
                plan.Slots[TrainingType.Descanso] = plan.Of(TrainingType.Descanso) + take;
                shift -= take;
            }
        }
        return plan;
    }

    // ---------- Escalação ----------

    /// <summary>Os 5 melhores disponíveis nas posições que maximizam o overall total (5 de até 7, por força bruta).</summary>
    public static void SelectLineup(CareerContext ctx, CareerState c, Team team)
    {
        var available = team.Roster.Where(id => c.Players.ContainsKey(id) && !c.Unavailable.ContainsKey(id)).ToList();
        if (available.Count < 5) return; // SeriesPlayer cobre com quem houver
        var best = new int[5];
        var bestScore = double.NegativeInfinity;
        var slot = new int[5];
        var used = new bool[available.Count];

        void Search(int pos, double score)
        {
            if (pos == 5)
            {
                if (score > bestScore) { bestScore = score; slot.CopyTo(best, 0); }
                return;
            }
            for (var i = 0; i < available.Count; i++)
            {
                if (used[i]) continue;
                var p = c.Players[available[i]];
                // Fora da posição principal rende menos e o time sabe disso.
                var value = ctx.Overall(p, pos + 1) - (p.Position == pos + 1 ? 0 : 2.5) - Math.Max(0, p.Fatigue - 60) / 20;
                used[i] = true;
                slot[pos] = available[i];
                Search(pos + 1, score + value);
                used[i] = false;
            }
        }
        Search(0, 0);

        var changes = best.Where((id, pos) => team.Starters[pos] >= 0 && team.Starters[pos] != id).Count();
        if (changes > 0)
            team.Teamplay = Math.Clamp(team.Teamplay + ctx.Config.Training.TeamplayPerStarterChange * changes, 0, 100);
        team.Starters = best;
        if (!best.Contains(team.CaptainId))
            team.CaptainId = best.MaxBy(id => c.Players[id].Attributes[Attribute.DraftIq] + c.Players[id].Attributes[Attribute.Leadership]);
    }

    /// <summary>Elenco abaixo de 5 jogadores disponíveis: contrata o melhor agente livre barato (stand-in, seção 12).</summary>
    public static void EnsurePlayable(CareerContext ctx, CareerState c, Team team)
    {
        var available = team.Roster.Count(id => c.Players.ContainsKey(id) && !c.Unavailable.ContainsKey(id));
        while (available < 5 && team.Roster.Count < ctx.Config.Economy.RosterMax)
        {
            var missing = Enumerable.Range(1, 5).FirstOrDefault(pos =>
                !team.Roster.Any(id => c.Players.ContainsKey(id) && !c.Unavailable.ContainsKey(id) && c.Players[id].Position == pos), 1);
            var fa = c.FreeAgents.Where(p => !c.Unavailable.ContainsKey(p.Id))
                .OrderByDescending(p => p.Position == missing ? 1 : 0).ThenBy(p => Economy.SalaryDemand(ctx, p)).FirstOrDefault();
            if (fa is null) return;
            WorldGenerator.Sign(ctx, c, team, fa, ContractRole.Reserva, c.Season).Origin = "stand-in";
            c.Transfers.Add(new Transfer(c.Season, c.Week, fa.Id, 0, team.Id, 0, c.Contracts[fa.Id].WeeklySalary));
            available++;
        }
    }

    /// <summary>
    /// Completa o elenco até <paramref name="target"/>: primeiro as posições sem ninguém, com o melhor agente livre
    /// que o caixa sustenta por uma temporada; se nada couber, o mais barato.
    /// </summary>
    public static void FillRoster(CareerContext ctx, CareerState c, Team team, IRandomSource rng, int target)
    {
        target = Math.Min(target, ctx.Config.Economy.RosterMax);
        while (team.Roster.Count < target)
        {
            var covered = team.Roster.Where(c.Players.ContainsKey).Select(id => c.Players[id].Position).ToHashSet();
            var need = Enumerable.Range(1, 5).Where(pos => !covered.Contains(pos)).DefaultIfEmpty(0).First();
            var expenses = Economy.WeeklyExpenses(c, team);
            var pool = c.FreeAgents.Where(p => need == 0 || p.Position == need).ToList();
            if (pool.Count == 0) pool = c.FreeAgents.ToList();
            if (pool.Count == 0) return;
            var budget = Economy.WeeklyBudget(ctx, c, team);
            // Reserva para as vagas que ainda faltam: com o elenco esvaziado na virada, o primeiro contratado não pode
            // levar o orçamento todo e deixar o resto do elenco para ser completado acima do teto.
            var reserveForSlots = c.FreeAgents.Select(p => Economy.SalaryDemand(ctx, p)).OrderBy(x => x)
                .Take(Math.Max(0, target - team.Roster.Count - 1)).Sum();
            var affordable = pool.Where(p => expenses + Economy.SalaryDemand(ctx, p) + reserveForSlots <= budget
                && team.Cash + ctx.Config.Calendar.SeasonWeeks * (team.WeeklySponsor - expenses - reserveForSlots - Economy.SalaryDemand(ctx, p)) > 0).ToList();
            // Nada cabe no orçamento: o mais barato do mercado, de qualquer posição se o da posição for caro
            // (jogar alguém fora da posição custa menos que afundar o caixa com contrato longo).
            Player pick;
            if (affordable.Count > 0) pick = affordable.MaxBy(p => ctx.Overall(p) + (p.Age <= 21 ? 0.5 : 0))!;
            else
            {
                var cheapAtPos = pool.MinBy(p => Economy.SalaryDemand(ctx, p))!;
                var cheapest = c.FreeAgents.MinBy(p => Economy.SalaryDemand(ctx, p))!;
                pick = Economy.SalaryDemand(ctx, cheapAtPos) > Economy.SalaryDemand(ctx, cheapest) + 1000 ? cheapest : cheapAtPos;
            }
            var poor = team.Cash < ctx.Config.Ai.CashBufferWeeks * team.WeeklySponsor;
            var endSeason = poor ? c.Season + (c.Week >= ctx.Config.Calendar.OffSeasonStart ? 1 : 0) : c.Season + 1 + rng.Next(0, 2);
            WorldGenerator.Sign(ctx, c, team, pick, need == 0 ? ContractRole.Reserva : ContractRole.Titular, endSeason).Origin = "agente livre";
            c.Transfers.Add(new Transfer(c.Season, c.Week, pick.Id, 0, team.Id, 0, c.Contracts[pick.Id].WeeklySalary));
            if (team.IsHuman) c.Message(InboxKind.Transferencia, $"Stand-in contratado: {pick.Nick}",
                $"O elenco ficou incompleto; {pick.Nick} (pos {pick.Position}) assinou por US$ {c.Contracts[pick.Id].WeeklySalary:N0}/semana.");
        }
        SelectLineup(ctx, c, team);
    }

    // ---------- Mercado (seção 8.1) ----------

    /// <summary>Uma decisão de mercado por semana de janela: vender se o caixa está negativo, comprar se há buraco no time.</summary>
    public static void Market(CareerContext ctx, CareerState c, Team team, IRandomSource rng, bool window, double reshuffleChance = 0)
    {
        var e = ctx.Config.Economy;
        var ai = ctx.Config.Ai;
        var expenses = Math.Max(1, Economy.WeeklyExpenses(c, team));

        // Endividado há semanas: troca o coach por um mais barato (e pior). Treino rende menos, mas o caixa respira.
        if (team.WeeksNegativeCash >= ai.CoachCutAfterWeeks && team.Coach is { } coach && coach.WeeklySalary > e.CoachSalaryMin * 1.2)
        {
            var quality = Math.Max(4, coach.Quality - 4);
            team.Coach = new Coach
            {
                Name = coach.Name + " (interino)", Quality = quality, Draft = Math.Max(3, coach.Draft - 4),
                PeopleManagement = coach.PeopleManagement, WeeklySalary = e.CoachSalaryMin,
            };
            if (team.IsHuman) c.Message(InboxKind.Geral, "Coach substituído", "Caixa negativo: entra um coach interino mais barato.");
        }

        // Vendas e compras de jogadores com contrato só nas janelas (seção 8.1).
        if (!window) return;

        // Caixa negativo ou folha acima do teto: primeiro reduzir a folha, depois pensar em comprar.
        if (team.Cash < 0 || expenses > Economy.WeeklyBudget(ctx, c, team) * ai.OverBudgetMargin)
        {
            SellOrRelease(ctx, c, team);
            return;
        }

        var avgByPos = LeagueAverageByPosition(ctx, c);
        var rich = team.Cash > ai.RichWeeks * expenses;

        // Caixa sobrando: investe em staff (seção 8.4). Coach melhor treina mais e custa mais.
        if (rich && team.Coach is { } oldCoach && oldCoach.Quality < ai.CoachUpgradeMaxQuality && !team.IsHuman)
        {
            var quality = Math.Min(ai.CoachUpgradeMaxQuality, oldCoach.Quality + 3);
            team.Coach = new Coach
            {
                Name = oldCoach.Name, Quality = quality, Draft = Math.Min(20, oldCoach.Draft + 2), PeopleManagement = oldCoach.PeopleManagement,
                WeeklySalary = Economy.RoundTo(e.CoachSalaryMin + (e.CoachSalaryMax - e.CoachSalaryMin) * (quality - 4) / 14, 100),
            };
        }
        var reshuffle = rng.NextDouble() < reshuffleChance;
        // Posição mais fraca em relação à média da liga.
        var filled = Enumerable.Range(1, 5).Where(pos => team.Starters[pos - 1] >= 0 && c.Players.ContainsKey(team.Starters[pos - 1])).ToList();
        if (filled.Count == 0) return;
        var weakest = filled
            .Select(pos => (pos, gap: ctx.Overall(c.Players[team.Starters[pos - 1]], pos) - avgByPos[pos - 1]))
            .MinBy(x => x.gap);
        var threshold = rich ? 1.0 : reshuffle ? 0.3 : -ai.BuyWhenBelowAverage;
        if (weakest.gap > threshold) return;

        var current = c.Players[team.Starters[weakest.pos - 1]];
        var currentOverall = ctx.Overall(current, weakest.pos);
        var budget = team.Cash - ai.CashBufferWeeks * expenses;
        if (budget <= 0) return;

        // Sustentável: a folha nova cabe no teto semanal e o caixa não fica negativo em uma temporada.
        var weeklyBudget = Economy.WeeklyBudget(ctx, c, team);
        bool Sustainable(double fee, double salary) =>
            expenses + salary <= weeklyBudget
            && team.Cash - fee + ctx.Config.Calendar.SeasonWeeks * (team.WeeklySponsor - expenses - salary) > 0;

        var candidates = new List<(Player P, double Fee, double Salary, double Gain)>();
        foreach (var p in c.Players.Values)
        {
            if (p.Position != weakest.pos || team.Roster.Contains(p.Id) || c.Unavailable.ContainsKey(p.Id)) continue;
            var gain = ctx.Overall(p, weakest.pos) - currentOverall;
            if (gain < 0.8) continue;
            var salary = Economy.SalaryDemand(ctx, p);
            double fee = 0;
            if (c.Contracts.TryGetValue(p.Id, out var contract))
            {
                var owner = c.Teams[contract.TeamId];
                if (owner.IsHuman || owner.Roster.Count <= e.RosterMin) continue;
                // Dono aceita ≥ 110% do valor (90% se o jogador está insatisfeito); não vende titular para rival da região
                // se ficaria sem substituto.
                var ratio = p.Morale < ctx.Config.Wellbeing.TransferRequestBelow ? e.TransferAcceptRatioUnhappy : e.TransferAcceptRatio;
                fee = Economy.MarketValue(ctx, p) * ratio;
                if (owner.Starters.Contains(p.Id) && owner.Roster.Count <= 5) continue;
            }
            // Aceite do jogador: salário e força do time; Mercenário só olha o salário.
            var currentSalary = c.Contracts.TryGetValue(p.Id, out var cur) ? cur.WeeklySalary : 0;
            if (salary < currentSalary * (p.Has(Trait.Mercenario) ? 1.1 : 1.0)) salary = Economy.RoundTo(currentSalary * 1.1, 10);
            if (fee > budget || !Sustainable(fee, salary)) continue;
            candidates.Add((p, fee, salary, gain));
        }
        if (candidates.Count == 0) return;
        var pick = candidates.OrderByDescending(x => x.Gain / Math.Sqrt(1 + x.Fee / 50_000 + x.Salary / 2000)).First();
        Buy(ctx, c, team, pick.P, pick.Fee, pick.Salary, rng);
    }

    public static void Buy(CareerContext ctx, CareerState c, Team buyer, Player p, double fee, double salary, IRandomSource rng)
    {
        var from = 0;
        if (c.Contracts.TryGetValue(p.Id, out var old))
        {
            var seller = c.Teams[old.TeamId];
            from = seller.Id;
            seller.Roster.Remove(p.Id);
            for (var i = 0; i < 5; i++) if (seller.Starters[i] == p.Id) seller.Starters[i] = -1;
            Economy.Post(c, seller, "Venda de jogador", fee);
            Economy.Post(c, buyer, "Compra de jogador", -fee);
            c.Contracts.Remove(p.Id);
            if (seller.IsHuman) c.Message(InboxKind.Transferencia, $"{p.Nick} vendido", $"Para {buyer.Name} por US$ {fee:N0}.");
        }
        // Folha que só cabe graças ao excesso de caixa: contrato curto, para não virar custo permanente.
        var stretch = Economy.WeeklyExpenses(c, buyer) + salary > buyer.WeeklySponsor * ctx.Config.Ai.PayrollToSponsor;
        var end = stretch ? c.Season + (c.Week >= ctx.Config.Calendar.OffSeasonStart ? 1 : 0) : c.Season + 1 + rng.Next(0, 2);
        WorldGenerator.Sign(ctx, c, buyer, p, ContractRole.Titular, end, salary).Origin = "compra";
        c.Transfers.Add(new Transfer(c.Season, c.Week, p.Id, from, buyer.Id, fee, salary));
        if (buyer.IsHuman) c.Message(InboxKind.Transferencia, $"Contratado: {p.Nick}", $"Taxa US$ {fee:N0}, salário US$ {salary:N0}/semana.");
        // Elenco acima do máximo: sai o reserva mais fraco.
        while (buyer.Roster.Count > ctx.Config.Economy.RosterMax) Release(ctx, c, buyer, WeakestReserve(ctx, c, buyer));
    }

    /// <summary>Caixa negativo: vende o jogador mais valioso fora do top 5 para quem puder pagar, ou libera um reserva.</summary>
    /// <summary>
    /// Reduz a folha: vende o salário mais alto (reserva primeiro; titular só se houver reposição no mercado) para um
    /// time que caiba no próprio teto. Sem comprador, rescinde só contrato quase no fim: rescindir contrato longo
    /// cobra de uma vez metade de tudo e afunda o caixa (era a espiral que quebrava times).
    /// </summary>
    public static void SellOrRelease(CareerContext ctx, CareerState c, Team team)
    {
        var e = ctx.Config.Economy;
        var sellable = team.Roster.Where(id => c.Players.ContainsKey(id) && c.Contracts.ContainsKey(id)).Select(id => c.Players[id])
            .OrderBy(p => team.Starters.Contains(p.Id) ? 1 : 0).ThenByDescending(p => c.Contracts[p.Id].WeeklySalary).ToList();
        foreach (var p in sellable)
        {
            var starter = team.Starters.Contains(p.Id);
            if (starter && !c.FreeAgents.Any(fa => fa.Position == p.Position)) continue;
            // Time endividado vende com desconto; quem tem caixa leva como reforço ou como reserva de qualidade.
            var distressed = team.Cash < 0;
            var fee = Economy.MarketValue(ctx, p) * (distressed ? ctx.Config.Ai.DistressedSaleRatio : 1);
            var salary = Economy.SalaryDemand(ctx, p);
            var buyer = c.Teams.Values.Where(t => t.Id != team.Id && !t.IsHuman && t.Roster.Count < e.RosterMax
                    && t.Cash - fee > ctx.Config.Ai.CashBufferWeeks * t.WeeklySponsor
                    && Economy.WeeklyExpenses(c, t) + salary <= Economy.WeeklyBudget(ctx, c, t)
                    && ctx.Overall(p) > ctx.Overall(c.Players[t.Starters[p.Position - 1] >= 0 ? t.Starters[p.Position - 1] : t.Roster[0]], p.Position)
                        - (distressed ? 1.0 : 0))
                .OrderByDescending(t => t.Cash).FirstOrDefault();
            if (buyer is null) continue;
            Buy(ctx, c, buyer, p, fee, salary, new SeededRandom(c.Seed + c.Week));
            if (team.Roster.Count < e.RosterMin) FillRoster(ctx, c, team, new SeededRandom(c.Seed + c.Week + 1), e.RosterMin);
            return;
        }
        if (team.Roster.Count <= e.RosterMin) return;
        var cheapToCut = team.Roster.Where(id => !team.Starters.Contains(id) && c.Contracts.ContainsKey(id))
            .Where(id => ReleaseCost(ctx, c, c.Contracts[id]) <= 6 * c.Contracts[id].WeeklySalary)
            .OrderByDescending(id => c.Contracts[id].WeeklySalary).FirstOrDefault(-1);
        if (cheapToCut >= 0) Release(ctx, c, team, c.Players[cheapToCut]);
    }

    public static double ReleaseCost(CareerContext ctx, CareerState c, Contract k)
    {
        var weeksLeft = (k.EndSeason - c.Season) * ctx.Config.Calendar.SeasonWeeks + (ctx.Config.Calendar.SeasonWeeks - c.Week);
        return Math.Max(0, weeksLeft) * k.WeeklySalary * ctx.Config.Economy.ReleaseCostRatio;
    }

    public static Player WeakestReserve(CareerContext ctx, CareerState c, Team team) =>
        team.Roster.Where(id => !team.Starters.Contains(id) && c.Players.ContainsKey(id)).Select(id => c.Players[id])
            .DefaultIfEmpty(c.Players[team.Roster.MinBy(id => ctx.Overall(c.Players[id]))])
            .MinBy(p => ctx.Overall(p))!;

    /// <summary>Rescisão (seção 8.2): custa 50% dos salários restantes até o fim do contrato.</summary>
    public static void Release(CareerContext ctx, CareerState c, Team team, Player p)
    {
        if (c.Contracts.TryGetValue(p.Id, out var contract))
        {
            var cost = ReleaseCost(ctx, c, contract);
            if (cost > 0) Economy.Post(c, team, "Rescisão", -cost);
            c.Contracts.Remove(p.Id);
        }
        team.Roster.Remove(p.Id);
        for (var i = 0; i < 5; i++) if (team.Starters[i] == p.Id) team.Starters[i] = -1;
        c.Transfers.Add(new Transfer(c.Season, c.Week, p.Id, team.Id, 0, 0, 0));
    }

    public static double[] LeagueAverageByPosition(CareerContext ctx, CareerState c)
    {
        var avg = new double[5];
        for (var pos = 1; pos <= 5; pos++)
        {
            var values = c.Teams.Values.Where(t => t.Starters[pos - 1] >= 0 && c.Players.ContainsKey(t.Starters[pos - 1]))
                .Select(t => ctx.Overall(c.Players[t.Starters[pos - 1]], pos)).ToList();
            avg[pos - 1] = values.Count == 0 ? 10 : values.Average();
        }
        return avg;
    }

    // ---------- Renovações (seção 8.2) ----------

    /// <summary>Off-season: renova quem ainda serve ao time e aceita; o resto vira agente livre na virada.</summary>
    public static void Renewals(CareerContext ctx, CareerState c, Team team, IRandomSource rng)
    {
        var strength = Economy.TeamStrength(ctx, c, team);
        foreach (var id in team.Roster.ToList())
        {
            if (!c.Contracts.TryGetValue(id, out var k) || k.EndSeason > c.Season) continue;
            var p = c.Players[id];
            var wantsToStay = p.Morale >= ctx.Config.Wellbeing.RefuseRenewBelow;
            var worthIt = ctx.Overall(p) >= strength - 1.5 && p.Age < 31;
            if (!wantsToStay || !worthIt) continue;
            // Renova pelo valor de mercado de hoje: veterano em queda também aceita ganhar menos.
            var salary = Economy.SalaryDemand(ctx, p);
            var expenses = Economy.WeeklyExpenses(c, team) - k.WeeklySalary + salary;
            // Fora do teto, só renova quem está entre os 3 melhores do elenco.
            var core = team.Roster.Where(c.Players.ContainsKey).OrderByDescending(x => ctx.Overall(c.Players[x])).Take(3).Contains(id);
            // Folga para os 3 melhores só com o caixa acima da reserva.
            var cap = Economy.WeeklyBudget(ctx, c, team);
            var healthy = team.Cash >= ctx.Config.Ai.CashBufferWeeks * team.WeeklySponsor;
            if (expenses > cap * (core && healthy ? ctx.Config.Ai.OverBudgetMargin : 1)) continue;
            if (team.Cash + ctx.Config.Calendar.SeasonWeeks * (team.WeeklySponsor - expenses) < 0 && !team.IsHuman) continue;
            k.WeeklySalary = salary;
            k.EndSeason = c.Season + 1 + rng.Next(0, 3);
            k.Origin = "renovação";
            if (team.IsHuman) c.Message(InboxKind.Contrato, $"{p.Nick} renovou", $"Até a temporada {k.EndSeason}, US$ {salary:N0}/semana.");
        }
    }
}
