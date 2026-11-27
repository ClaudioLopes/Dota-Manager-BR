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
            var price = ClubPrice(ctx, owner, p);
            if (offer.TransferFee < price)
                return new(false, $"{owner.Name} quer pelo menos US$ {price:N0} (valor de mercado US$ {Economy.MarketValue(ctx, p):N0}" +
                    (IsStarter(owner, p) ? $"; {p.Nick} é titular lá" : "") + ").");
        }
        if (buyer.Cash < offer.TransferFee) return new(false, "Caixa insuficiente para a taxa.");

        var current = c.Contracts.TryGetValue(p.Id, out var k) ? k.WeeklySalary : 0;
        var reference = Math.Max(Economy.SalaryDemand(ctx, p), current);
        return PlayerAccepts(ctx, c, buyer, owner, p, offer.WeeklySalary, reference, offer.Role);
    }

    public static bool IsStarter(Team owner, Player p) => owner.Starters.Contains(p.Id);

    /// <summary>Taxa mínima que o clube dono aceita: valor × razão (mais cara se o jogador é titular lá).</summary>
    public static double ClubPrice(CareerContext ctx, Team owner, Player p)
    {
        var e = ctx.Config.Economy;
        var ratio = p.Morale < ctx.Config.Wellbeing.TransferRequestBelow ? e.TransferAcceptRatioUnhappy : e.TransferAcceptRatio;
        if (IsStarter(owner, p)) ratio += e.StarterFeeBonus;
        return Economy.MarketValue(ctx, p) * ratio;
    }

    /// <summary>
    /// Aceite do jogador: salário oferecido contra a referência (o que pede ou ganha hoje), ajustado pela força do elenco,
    /// pelo prestígio do clube, pelo papel prometido e por ele ser titular onde está.
    /// </summary>
    public static OfferResult PlayerAccepts(CareerContext ctx, CareerState c, Team buyer, Team? owner, Player p,
        double salary, double reference, ContractRole role)
    {
        var e = ctx.Config.Economy;
        var salaryRatio = salary / Math.Max(1, reference);
        var current = c.Contracts.TryGetValue(p.Id, out var k) ? k.WeeklySalary : 0;
        if (p.Has(Trait.Mercenario))
            return salaryRatio >= 1 ? new(true, "Aceitou pelo salário.") : new(false, $"Mercenário: quer pelo menos US$ {reference:N0}/semana.");
        if (p.Morale < ctx.Config.Wellbeing.RefuseRenewBelow && owner is null && current > 0)
            return new(false, "Moral baixa demais para negociar.");
        if (p.Has(Trait.EgoAlto) && role == ContractRole.Reserva) return new(false, "Ego alto: não aceita ser reserva.");
        var starter = owner is not null && IsStarter(owner, p);
        if (starter && role == ContractRole.Reserva) return new(false, $"{p.Nick} é titular em {owner!.Name} e não troca isso para ser reserva.");

        var strengthDiff = Economy.TeamStrength(ctx, c, buyer) - (owner is null ? 0 : Economy.TeamStrength(ctx, c, owner));
        var needed = 1.0 - (strengthDiff > 0.5 ? 0.1 : 0) - (role == ContractRole.Titular ? 0.05 : 0) + (strengthDiff < -1 ? 0.1 : 0);
        var reasons = new List<string>();
        // Prestígio: clube menor que o atual (ou que o clube típico da liga, para agente livre) precisa pagar mais.
        var gap = ReferencePrestige(c, buyer, owner) - buyer.Prestige;
        if (gap > 0)
        {
            // Agente livre está sem clube: é menos exigente (metade do adicional).
            var premium = Math.Min(e.PrestigePremiumMax, gap / 10 * e.PrestigePremiumPer10) * (owner is null ? 0.5 : 1);
            needed += premium;
            if (premium >= 0.025) reasons.Add($"seu time tem menos prestígio que {(owner is null ? "os clubes que ele espera" : owner.Name)}");
        }
        if (starter)
        {
            needed += e.StarterLeavePremium;
            reasons.Add($"ele é titular em {owner!.Name}");
        }
        if (salaryRatio >= needed) return new(true, "Proposta aceita.");
        var why = reasons.Count > 0 ? $" ({string.Join(" e ", reasons)})" : "";
        return new(false, $"Quer pelo menos US$ {reference * needed:N0}/semana{why}.");
    }

    /// <summary>Prestígio de referência do jogador: o do clube atual, ou o mediano da 1ª divisão da região do comprador.</summary>
    private static double ReferencePrestige(CareerState c, Team buyer, Team? owner)
    {
        if (owner is not null) return owner.Prestige;
        var league = c.TeamsIn(buyer.Region).Select(t => t.Prestige).Order().ToList();
        return league.Count == 0 ? buyer.Prestige : league[league.Count / 2];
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
