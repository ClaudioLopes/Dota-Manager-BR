using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>Proposta do manager por um jogador (seção 8.1): agente livre ou com contrato (taxa ao clube dono).</summary>
public sealed record Offer(int PlayerId, double WeeklySalary, int Seasons, ContractRole Role, double TransferFee = 0);

public sealed record OfferResult(bool Accepted, string Reason);

/// <summary>Aceite do clube e do jogador (seção 8.1).</summary>
public static class Offers
{
    public static OfferResult Evaluate(CareerContext ctx, CareerState c, Team buyer, Offer offer)
    {
        var e = ctx.Config.Economy;
        if (!c.Players.TryGetValue(offer.PlayerId, out var p)) return new(false, "Jogador não existe.");
        if (buyer.Roster.Contains(p.Id)) return new(false, "O jogador já está no seu elenco.");
        if (buyer.Roster.Count >= e.RosterMax) return new(false, $"Elenco cheio ({e.RosterMax} jogadores).");
        if (offer.Seasons is < 1 or > 3) return new(false, "Contrato de 1 a 3 temporadas.");

        var owner = c.TeamOf(p.Id);
        if (owner is not null)
        {
            if (!ctx.Config.Calendar.TransferWindows.Contains(c.Week))
                return new(false, "Fora da janela de transferências: só agentes livres agora.");
            if (owner.Roster.Count <= e.RosterMin) return new(false, $"{owner.Name} não pode ficar com menos de {e.RosterMin} jogadores.");
            var value = Economy.MarketValue(ctx, p);
            var ratio = p.Morale < ctx.Config.Wellbeing.TransferRequestBelow ? e.TransferAcceptRatioUnhappy : e.TransferAcceptRatio;
            if (offer.TransferFee < value * ratio)
                return new(false, $"{owner.Name} quer pelo menos US$ {value * ratio:N0} (valor de mercado US$ {value:N0}).");
        }
        if (buyer.Cash < offer.TransferFee) return new(false, "Caixa insuficiente para a taxa.");

        // Aceite do jogador: salário (contra o que pede e o que ganha hoje), força do time e papel prometido.
        var current = c.Contracts.TryGetValue(p.Id, out var k) ? k.WeeklySalary : 0;
        var reference = Math.Max(Economy.SalaryDemand(ctx, p), current);
        var salaryRatio = offer.WeeklySalary / Math.Max(1, reference);
        if (p.Has(Trait.Mercenario))
            return salaryRatio >= 1 ? new(true, "Aceitou pelo salário.") : new(false, $"Mercenário: quer pelo menos US$ {reference:N0}/semana.");
        if (p.Morale < ctx.Config.Wellbeing.RefuseRenewBelow && owner is null && current > 0)
            return new(false, "Moral baixa demais para negociar.");
        if (p.Has(Trait.EgoAlto) && offer.Role == ContractRole.Reserva) return new(false, "Ego alto: não aceita ser reserva.");

        var strengthDiff = Economy.TeamStrength(ctx, c, buyer) - (owner is null ? 0 : Economy.TeamStrength(ctx, c, owner));
        var needed = 1.0 - (strengthDiff > 0.5 ? 0.1 : 0) - (offer.Role == ContractRole.Titular ? 0.05 : 0) + (strengthDiff < -1 ? 0.1 : 0);
        return salaryRatio >= needed
            ? new(true, "Proposta aceita.")
            : new(false, $"Quer pelo menos US$ {reference * needed:N0}/semana.");
    }

    /// <summary>Avalia e, se aceita, executa a contratação.</summary>
    public static OfferResult Make(CareerContext ctx, CareerState c, Team buyer, Offer offer)
    {
        var result = Evaluate(ctx, c, buyer, offer);
        if (!result.Accepted) return result;
        var p = c.Players[offer.PlayerId];
        if (c.TeamOf(p.Id) is not null)
            AiManager.Buy(ctx, c, buyer, p, offer.TransferFee, offer.WeeklySalary, new SeededRandom(c.Seed + c.Week));
        else
        {
            WorldGenerator.Sign(ctx, c, buyer, p, offer.Role, c.Season + offer.Seasons - 1, offer.WeeklySalary).Origin = "agente livre";
            c.Transfers.Add(new Transfer(c.Season, c.Week, p.Id, 0, buyer.Id, 0, offer.WeeklySalary));
        }
        var contract = c.Contracts[p.Id];
        contract.EndSeason = c.Season + offer.Seasons - 1;
        contract.PromisedRole = offer.Role;
        contract.WeeklySalary = offer.WeeklySalary;
        return result;
    }
}
