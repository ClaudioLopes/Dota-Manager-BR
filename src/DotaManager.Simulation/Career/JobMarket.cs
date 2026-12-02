using DotaManager.Domain.Career;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>
/// Manager demitido recebe propostas de outros times da mesma região (1ª ou 2ª divisão), em geral de menos
/// prestígio que o time que o demitiu. Aceitar uma assume o novo time; o antigo volta para a IA.
/// </summary>
public static class JobMarket
{
    /// <summary>As propostas do demitido (geradas uma vez, com RNG próprio, e guardadas na carreira).</summary>
    public static IReadOnlyList<int> Offers(CareerContext ctx, CareerState c)
    {
        if (!c.Fired) return [];
        c.JobOffers.RemoveAll(id => !c.Teams.TryGetValue(id, out var t) || t.IsHuman);
        if (c.JobOffers.Count > 0) return c.JobOffers;

        var cfg = ctx.Config.Board;
        var old = c.HumanTeam;
        var rng = new SeededRandom(unchecked(c.Seed * 59 + c.Season * 1_013 + c.Week * 37 + 4_242));
        var region = c.Teams.Values.Where(t => !t.IsHuman && t.Region == old.Region).OrderBy(t => t.Id).ToList();
        // Quem foi demitido não volta para um time maior: só times com prestígio até o do antigo (+ uma folga).
        var pool = region.Where(t => t.Prestige <= old.Prestige + cfg.JobOfferPrestigeSlack).ToList();
        if (pool.Count < cfg.JobOffers) pool = region.OrderBy(t => t.Prestige).Take(Math.Max(cfg.JobOffers, pool.Count)).ToList();
        while (c.JobOffers.Count < cfg.JobOffers && pool.Count > 0)
        {
            var pick = pool[rng.Next(0, pool.Count)];
            pool.Remove(pick);
            c.JobOffers.Add(pick.Id);
        }
        return c.JobOffers;
    }

    /// <summary>Assume o time escolhido: confiança nova, meta da diretoria do novo time, o antigo volta para a IA.</summary>
    public static OfferResult Accept(CareerContext ctx, CareerState c, int teamId)
    {
        if (!c.Fired) return new(false, "Você não está procurando emprego.");
        if (!Offers(ctx, c).Contains(teamId) || !c.Teams.TryGetValue(teamId, out var next)) return new(false, "Essa proposta não existe.");

        var old = c.HumanTeam;
        old.IsHuman = false;
        AiManager.SelectLineup(ctx, c, old);
        next.IsHuman = true;
        c.HumanTeamId = next.Id;

        c.Fired = false;
        c.JobOffers.Clear();
        c.BoardConfidence = ctx.Config.Board.RehireConfidence;
        c.Goal = next.Division == SecondDivision.Division ? SeasonGoal.SubirDeDivisao : Board.GoalFor(next.Prestige);
        c.LiveDraftLossStreak = 0;
        c.LiveGame = null;
        // O que era do time antigo não vale para o novo: vendas, propostas recebidas e o contrato de patrocínio.
        c.ForSale.Clear();
        foreach (var o in c.ReceivedOffers.Where(o => o.Status == OfferStatus.Pendente)) o.Status = OfferStatus.Expirada;
        c.Sponsor = null;
        c.SponsorOffers.Clear();

        c.Message(InboxKind.Diretoria, $"Novo emprego: {next.Name}",
            $"Você é o novo manager do {next.Name}. Confiança da diretoria: {c.BoardConfidence:0}. Meta da temporada: {Board.Describe(c.Goal)}.");
        return new(true, $"Você assumiu o {next.Name}.");
    }
}
