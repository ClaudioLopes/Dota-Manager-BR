using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>Troca: um jogador do time humano por um de um time da IA, com dinheiro para cobrir a diferença.</summary>
/// <param name="Cash">Positivo: o humano paga ao outro time. Negativo: o outro time paga ao humano.</param>
public sealed record TradeOffer(int MyPlayerId, int TheirPlayerId, double Cash);

/// <param name="MinCash">O mínimo que o outro time aceita (negativo: o máximo que ele paga para fazer a troca).</param>
/// <param name="Problem">Motivo que dinheiro não resolve (fora da janela, sem uso para o jogador, folha estourada).</param>
public sealed record TradeQuote(double MinCash, double TheirValue, double MyValueForThem, string? Problem);

public static class Trades
{
    /// <summary>Quanto o outro time pede para fazer a troca, e se há algum impedimento.</summary>
    public static TradeQuote Quote(CareerContext ctx, CareerState c, int myPlayerId, int theirPlayerId)
    {
        var e = ctx.Config.Economy;
        var o = ctx.Config.Office;
        var human = c.HumanTeam;
        if (!human.Roster.Contains(myPlayerId) || !c.Players.TryGetValue(myPlayerId, out var mine))
            return new(0, 0, 0, "Esse jogador não está no seu elenco.");
        if (!c.Players.TryGetValue(theirPlayerId, out var theirs) || c.TeamOf(theirPlayerId) is not { IsHuman: false } owner)
            return new(0, 0, 0, "Só dá para trocar com jogador de outro time.");

        var theirValue = Offers.ClubPrice(ctx, owner, theirs);
        var myValue = Economy.MarketValue(ctx, mine) * o.TradeValueFactor;
        var minCash = Economy.RoundTo(theirValue - myValue, 1000);

        string? problem = null;
        if (!ctx.Config.Calendar.TransferWindows.Contains(c.Week)) problem = "Fora da janela de transferências.";
        else if (Gain(ctx, c, owner, mine, theirs) < o.TradeMinGain)
            problem = $"{owner.Name} não tem lugar para {mine.Nick}: o time já tem gente melhor na posição {mine.Position}.";
        else if (Offers.PlayerAccepts(ctx, c, human, owner, theirs, Salary(c, theirs), Salary(c, theirs), ContractRole.Titular) is { Accepted: false } no)
            problem = no.Reason.StartsWith("Quer pelo menos")
                ? $"{theirs.Nick} recusa a troca mantendo o salário de hoje. {no.Reason} Para isso, faça uma proposta normal."
                : no.Reason;
        else if (Salary(c, mine) > Salary(c, theirs)
                 && Economy.WeeklyExpenses(c, owner) - Salary(c, theirs) + Salary(c, mine) > Economy.WeeklyBudget(ctx, c, owner))
            problem = $"O salário de {mine.Nick} não cabe na folha de {owner.Name}.";
        return new(minCash, Economy.RoundTo(theirValue, 1000), Economy.RoundTo(myValue, 1000), problem);
    }

    /// <summary>Avalia e, se o outro time aceita, faz a troca. Os dois mantêm os contratos que têm hoje.</summary>
    public static OfferResult Make(CareerContext ctx, CareerState c, TradeOffer offer)
    {
        var q = Quote(ctx, c, offer.MyPlayerId, offer.TheirPlayerId);
        if (q.Problem is not null) return new(false, q.Problem);
        var human = c.HumanTeam;
        var mine = c.Players[offer.MyPlayerId];
        var theirs = c.Players[offer.TheirPlayerId];
        var owner = c.TeamOf(theirs.Id)!;
        if (offer.Cash < q.MinCash)
            return new(false, q.MinCash > 0
                ? $"{owner.Name} quer pelo menos US$ {q.MinCash:N0} além de {mine.Nick}."
                : $"{owner.Name} paga no máximo US$ {-q.MinCash:N0} além de {theirs.Nick}.");
        if (offer.Cash > 0 && human.Cash < offer.Cash) return new(false, "Caixa insuficiente para a diferença.");
        if (offer.Cash < 0 && owner.Cash < -offer.Cash) return new(false, $"{owner.Name} não tem caixa para pagar a diferença.");

        Move(c, mine, human, owner);
        Move(c, theirs, owner, human);
        // Quem chega assume a vaga de titular que ficou aberta na posição dele; a IA refaz a escalação.
        if (human.Starters[theirs.Position - 1] < 0) human.Starters[theirs.Position - 1] = theirs.Id;
        AiManager.SelectLineup(ctx, c, owner);
        if (offer.Cash != 0)
        {
            Economy.Post(c, human, "Troca de jogadores", -offer.Cash);
            Economy.Post(c, owner, "Troca de jogadores", offer.Cash);
        }
        c.Transfers.Add(new Transfer(c.Season, c.Week, mine.Id, human.Id, owner.Id, Math.Max(0, -offer.Cash), c.Contracts[mine.Id].WeeklySalary));
        c.Transfers.Add(new Transfer(c.Season, c.Week, theirs.Id, owner.Id, human.Id, Math.Max(0, offer.Cash), c.Contracts[theirs.Id].WeeklySalary));
        c.ForSale.Remove(mine.Id);
        foreach (var x in IncomingOffers.Pending(c).Where(x => x.PlayerId == mine.Id)) x.Status = OfferStatus.Expirada;

        var money = offer.Cash switch
        {
            > 0 => $" Você pagou US$ {offer.Cash:N0}.",
            < 0 => $" {owner.Name} pagou US$ {-offer.Cash:N0}.",
            _ => "",
        };
        var text = $"{theirs.Nick} chega de {owner.Name}; {mine.Nick} vai para lá.{money} Os contratos continuam os mesmos.";
        c.Message(InboxKind.Transferencia, $"Troca: {mine.Nick} por {theirs.Nick}", text);
        return new(true, text);
    }

    private static double Salary(CareerState c, Player p) => c.Contracts.TryGetValue(p.Id, out var k) ? k.WeeklySalary : 0;

    /// <summary>Quanto o jogador que chega melhora a posição dele no outro time (sem contar quem está saindo).</summary>
    private static double Gain(CareerContext ctx, CareerState c, Team owner, Player incoming, Player outgoing)
    {
        var pos = incoming.Position;
        var best = owner.Roster.Where(id => id != outgoing.Id && c.Players.ContainsKey(id))
            .Select(id => c.Players[id]).Where(p => p.Position == pos)
            .Select(p => ctx.Overall(p, pos)).DefaultIfEmpty(0).Max();
        return ctx.Overall(incoming, pos) - best;
    }

    private static void Move(CareerState c, Player p, Team from, Team to)
    {
        from.Roster.Remove(p.Id);
        for (var i = 0; i < 5; i++) if (from.Starters[i] == p.Id) from.Starters[i] = -1;
        to.Roster.Add(p.Id);
        var k = c.Contracts[p.Id];
        k.TeamId = to.Id;
        k.Origin = "troca";
        k.WeeksRoleBroken = 0;
    }
}
