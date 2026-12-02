using DotaManager.Domain.Career;
using DotaManager.Domain.Draft;
using DotaManager.Simulation.Career;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Application.Career;

/// <summary>Resultado de um comando do manager: ok ou o motivo da recusa.</summary>
public sealed record CommandResult(bool Ok, string Message)
{
    public static CommandResult Success(string message = "OK") => new(true, message);
    public static CommandResult Fail(string message) => new(false, message);
}

/// <summary>
/// Casos de uso da semana (DESIGN.md 9.1): o que o manager humano decide antes de avançar a semana.
/// Valida e delega para a Simulation; a persistência entra na Fase 4.
/// </summary>
public sealed class CareerService(CareerContext ctx)
{
    public CareerState NewCareer(NewCareerOptions options) => WorldGenerator.Create(ctx, options);

    /// <summary>
    /// Avança a semana. Com interferência "ao vivo", para no draft do time humano (report.AwaitingDraft); depois do
    /// draft, chamar de novo continua a mesma semana.
    /// </summary>
    public WeekReport AdvanceWeek(CareerState c) =>
        c.Fired
            ? throw new InvalidOperationException("Manager demitido: a carreira terminou.")
            : CareerEngine.AdvanceWeek(ctx, c, new AdvanceOptions { Autopilot = false, AllowLiveDraft = true });

    /// <summary>Estado do draft ao vivo: passo atual, bans, picks, sugestões da IA e DraftScore dos dois lados.</summary>
    public DotaManager.Simulation.Draft.DraftEngine? LiveDraft(CareerState c) =>
        c.LiveGame is null ? null : CareerEngine.LiveDraft(ctx, c);

    public CommandResult LiveDraftAction(CareerState c, int heroId, int slot)
    {
        try
        {
            var (finished, message) = CareerEngine.ApplyLiveAction(ctx, c, heroId, slot);
            return CommandResult.Success(finished ? $"Draft concluído. {message}" : message);
        }
        catch (InvalidOperationException ex)
        {
            return CommandResult.Fail(ex.Message);
        }
    }

    /// <summary>Partida ao vivo (com as chamadas feitas). Null se não há partida em andamento.</summary>
    public DotaManager.Simulation.Match.MatchResult? LiveMatch(CareerState c) =>
        c.LiveGame is { DraftDone: true } ? CareerEngine.LiveMatch(ctx, c) : null;

    /// <summary>Propostas de emprego do manager demitido (times da mesma região).</summary>
    public IReadOnlyList<int> JobOffers(CareerState c) => JobMarket.Offers(ctx, c);

    public CommandResult AcceptJob(CareerState c, int teamId) => From(JobMarket.Accept(ctx, c, teamId));

    public CommandResult SetWatchLive(CareerState c, bool enabled)
    {
        c.WatchLive = enabled;
        return CommandResult.Success(enabled
            ? "A semana vai parar nos seus jogos para você acompanhar ao vivo."
            : "Seus jogos serão simulados direto, sem parar (o draft ao vivo continua se a interferência for \"Ao vivo\").");
    }

    public CommandResult AdvanceLiveMatch(CareerState c, double toMinute) => Try(() =>
    {
        var (finished, message) = CareerEngine.AdvanceLiveMatch(ctx, c, toMinute);
        return finished ? $"Partida concluída. {message}" : message;
    });

    public CommandResult CallStance(CareerState c, MatchStance stance, double minute) =>
        Try(() => CareerEngine.CallStance(ctx, c, stance, minute));

    public CommandResult FinishLiveMatch(CareerState c) => Try(() => $"Partida concluída. {CareerEngine.FinishLiveMatch(ctx, c)}");

    private static CommandResult Try(Func<string> action)
    {
        try { return CommandResult.Success(action()); }
        catch (InvalidOperationException ex) { return CommandResult.Fail(ex.Message); }
    }

    /// <summary>Plano de treino: exatamente 10 slots (seção 5).</summary>
    public CommandResult SetTrainingPlan(CareerState c, TrainingPlan plan)
    {
        if (plan.Total != TrainingPlan.SlotsPerWeek) return CommandResult.Fail($"Distribua exatamente {TrainingPlan.SlotsPerWeek} slots (agora: {plan.Total}).");
        if (plan.Slots.Values.Any(v => v < 0)) return CommandResult.Fail("Slots não podem ser negativos.");
        if (plan.Of(TrainingType.Scouting) > 1) return CommandResult.Fail("Scouting do adversário usa no máximo 1 slot.");
        c.HumanTeam.Training = plan;
        return CommandResult.Success();
    }

    /// <summary>Escalação: 5 jogadores distintos do elenco, um por posição, e o capitão entre eles.</summary>
    public CommandResult SetLineup(CareerState c, int[] starters, int captainId)
    {
        var team = c.HumanTeam;
        if (starters.Length != 5 || starters.Distinct().Count() != 5) return CommandResult.Fail("Escale 5 jogadores diferentes.");
        if (starters.Any(id => !team.Roster.Contains(id))) return CommandResult.Fail("Só jogadores do elenco.");
        if (!starters.Contains(captainId)) return CommandResult.Fail("O capitão precisa estar entre os titulares.");
        var changes = starters.Where((id, pos) => team.Starters[pos] >= 0 && team.Starters[pos] != id).Count();
        if (changes > 0)
            team.Teamplay = Math.Clamp(team.Teamplay + ctx.Config.Training.TeamplayPerStarterChange * changes, 0, 100);
        team.Starters = [.. starters];
        team.CaptainId = captainId;
        return CommandResult.Success(changes > 0 ? $"{changes} troca(s) de titular: teamplay −{-ctx.Config.Training.TeamplayPerStarterChange * changes:0}." : "Escalação mantida.");
    }

    /// <summary>Instruções de draft (seção 6.2): até 3 bans prioritários e um estilo.</summary>
    public CommandResult SetDraftInstructions(CareerState c, DraftInterference level, IReadOnlyList<int> priorityBans, DraftStyle style)
    {
        if (priorityBans.Count > 3) return CommandResult.Fail("No máximo 3 bans prioritários.");
        if (priorityBans.Any(id => ctx.Meta.IndexOf(id) < 0)) return CommandResult.Fail("Herói desconhecido nos bans.");
        c.HumanTeam.Guidelines = new DraftGuidelines { Level = level, PriorityBans = [.. priorityBans], Style = style };
        return CommandResult.Success();
    }

    public CommandResult MakeOffer(CareerState c, Offer offer)
    {
        var r = Offers.Make(ctx, c, c.HumanTeam, offer);
        return new CommandResult(r.Accepted, r.Reason);
    }

    /// <summary>Renovação (seção 8.2): só no último ano do contrato; o jogador aceita conforme moral e salário pedido.</summary>
    public CommandResult RenewContract(CareerState c, int playerId, double weeklySalary, int seasons, ContractRole role) =>
        From(Renewal.Renew(ctx, c, c.HumanTeam, playerId, weeklySalary, seasons, role));

    public CommandResult AcceptReceivedOffer(CareerState c, int offerId) => From(IncomingOffers.Accept(ctx, c, offerId));

    public TradeQuote TradeQuote(CareerState c, int myPlayerId, int theirPlayerId) => Trades.Quote(ctx, c, myPlayerId, theirPlayerId);

    public CommandResult Trade(CareerState c, TradeOffer offer) => From(Trades.Make(ctx, c, offer));

    public CommandResult ListForSale(CareerState c, int playerId, bool list) => From(IncomingOffers.ListForSale(ctx, c, playerId, list));

    public CommandResult RejectReceivedOffer(CareerState c, int offerId) => From(IncomingOffers.Reject(ctx, c, offerId));

    /// <summary>Coaches disponíveis nesta temporada (seção 8.4).</summary>
    public IReadOnlyList<Coach> CoachMarket(CareerState c) => CoachOffice.Market(ctx, c);

    public double CoachHireCost(CareerState c, Coach coach) => CoachOffice.HireCost(ctx, c.HumanTeam, coach);

    public CommandResult HireCoach(CareerState c, int index) => From(CoachOffice.Hire(ctx, c, index));

    public CommandResult ChooseSponsor(CareerState c, int dealId) => From(Sponsors.Choose(ctx, c, dealId));

    public bool SponsorChoicePending(CareerState c) => Sponsors.ChoicePending(ctx, c);

    public CommandResult Watch(CareerState c, int playerId, bool watch) => From(Scouting.Watch(ctx, c, playerId, watch));

    /// <summary>Relatório do adversário: exige 1 slot de "Scouting do adversário" no plano da semana.</summary>
    public (ScoutReport? Report, string Message) ScoutReport(CareerState c, int? teamId)
    {
        if (c.HumanTeam.Training.Of(TrainingType.Scouting) == 0)
            return (null, "Coloque 1 slot de \"Scouting do adversário\" no plano de treino para o scout preparar o relatório.");
        var id = teamId ?? Scouting.NextOpponent(c);
        if (id is null) return (null, "Sem adversário marcado por enquanto.");
        if (!c.Teams.ContainsKey(id.Value) || id == c.HumanTeamId) return (null, "Time inválido.");
        return (Scouting.Report(ctx, c, id.Value), "OK");
    }

    private static CommandResult From(OfferResult r) => new(r.Accepted, r.Reason);

    /// <summary>Rescisão (seção 8.2): custa 50% dos salários restantes; o elenco não fica abaixo de 5.</summary>
    public CommandResult Release(CareerState c, int playerId)
    {
        var team = c.HumanTeam;
        if (!team.Roster.Contains(playerId)) return CommandResult.Fail("Jogador não está no elenco.");
        if (team.Roster.Count <= ctx.Config.Economy.RosterMin) return CommandResult.Fail($"O elenco não pode ficar com menos de {ctx.Config.Economy.RosterMin}.");
        var cost = AiManager.ReleaseCost(ctx, c, c.Contracts[playerId]);
        AiManager.Release(ctx, c, team, c.Players[playerId]);
        return CommandResult.Success($"Rescisão paga: US$ {cost:N0}.");
    }
}
