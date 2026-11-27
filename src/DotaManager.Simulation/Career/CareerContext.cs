using DotaManager.Domain.Calibration;
using DotaManager.Domain.Career;
using DotaManager.Domain.Draft;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Meta;
using DotaManager.Simulation.Players;

namespace DotaManager.Simulation.Career;

/// <summary>Tudo que a carreira precisa e não muda entre semanas: meta, constantes, geradores.</summary>
public sealed class CareerContext(
    MetaContext meta,
    BalanceConfig balance,
    CareerConfig config,
    IReadOnlyList<DraftStep> draftOrder,
    PositionWeights weights,
    ArchetypeFile archetypes,
    NameData names,
    IReadOnlySet<string> reservedNicks,
    TeamStyles? styles)
{
    public MetaContext Meta { get; } = meta;
    public BalanceConfig Balance { get; } = balance;
    public CareerConfig Config { get; } = config;
    public IReadOnlyList<DraftStep> DraftOrder { get; } = draftOrder;
    public PositionWeights Weights { get; } = weights;
    public ArchetypeFile Archetypes { get; } = archetypes;
    public NameData Names { get; } = names;
    public IReadOnlySet<string> ReservedNicks { get; } = reservedNicks;
    public TeamStyles? Styles { get; } = styles;

    public double Overall(Player p, int? position = null) => Weights.Overall(p.Attributes, position ?? p.Position);

    /// <summary>Mesmo jogo com outro snapshot do meta (cada carreira fica no patch dela até a virada).</summary>
    public CareerContext WithMeta(MetaContext meta) =>
        new(meta, Balance, Config, DraftOrder, Weights, Archetypes, Names, ReservedNicks, Styles);
}

/// <summary>Valor de mercado, salário e lançamentos financeiros (seção 8).</summary>
public static class Economy
{
    /// <summary>Arredonda para o múltiplo mais próximo (Math.Round não aceita casas negativas).</summary>
    public static double RoundTo(double value, double step) => Math.Round(value / step) * step;

    /// <summary>Valor = base × (overall/10)³ × f_idade × f_meta (seção 8.1).</summary>
    public static double MarketValue(CareerContext ctx, Player p)
    {
        var overall = ctx.Overall(p);
        var ageFactor = p.Age <= 21 ? 1.2 : p.Age <= 26 ? 1.0 : p.Age <= 29 ? 0.8 : 0.5;
        return Economy.RoundTo(ctx.Config.Economy.MarketValueBase * Math.Pow(overall / 10, 3) * ageFactor * MetaFactor(ctx, p), 100);
    }

    /// <summary>f_meta de 0,8 a 1,2: o HeroPower médio dos 5 melhores heróis do pool no patch atual.</summary>
    public static double MetaFactor(CareerContext ctx, Player p)
    {
        var top = p.HeroPool
            .Select(h => ctx.Meta.IndexOf(h.HeroId)).Where(i => i >= 0)
            .Select(i => ctx.Meta.Power[i]).OrderByDescending(x => x).Take(5).ToList();
        if (top.Count == 0) return 0.8;
        return Math.Clamp(0.8 + (top.Average() - 45) / 50, 0.8, 1.2);
    }

    /// <summary>Salário semanal que o jogador pede: base + (overall − offset)^expoente × fator, até o máximo.</summary>
    public static double SalaryDemand(CareerContext ctx, Player p)
    {
        var e = ctx.Config.Economy;
        var over = Math.Max(0, ctx.Overall(p) - e.SalaryOffset);
        var salary = Math.Min(e.SalaryMax, e.SalaryBase + Math.Pow(over, e.SalaryExponent) * e.SalaryPerOverallSq);
        if (p.Has(Trait.Mercenario)) salary *= e.MercenarySalaryMultiplier;
        return Economy.RoundTo(Math.Min(e.SalaryMax * 1.2, salary), 10);
    }

    /// <summary>
    /// Teto de despesa semanal que a IA aceita: o patrocínio com folga, mais (caixa − reserva) espalhado em
    /// algumas temporadas. Funciona nos dois sentidos: com caixa sobrando o time investe; abaixo da reserva o teto
    /// fica menor que o patrocínio e o time reconstrói o caixa. Sem isso a IA queimava a reserva e quebrava.
    /// </summary>
    public static double WeeklyBudget(CareerContext ctx, Domain.Career.Career c, Team t)
    {
        var ai = ctx.Config.Ai;
        var reserve = ai.CashBufferWeeks * t.WeeklySponsor;
        var spread = ai.ExcessSpendSeasons * ctx.Config.Calendar.SeasonWeeks;
        // O excesso de caixa só estica o teto até um limite: caixa grande não vira folha permanente.
        var excess = Math.Min((t.Cash - reserve) / spread, t.WeeklySponsor * ai.MaxExcessShare);
        return Math.Max(t.WeeklySponsor * 0.6, t.WeeklySponsor * ai.PayrollToSponsor + excess);
    }

    public static double WeeklyExpenses(Domain.Career.Career c, Team t) =>
        t.Roster.Sum(id => c.Contracts.TryGetValue(id, out var k) ? k.WeeklySalary : 0) + (t.Coach?.WeeklySalary ?? 0);

    public static void Post(Domain.Career.Career c, Team t, string category, double amount)
    {
        t.Cash += amount;
        c.Finance.Add(new FinanceEntry(c.Season, c.Week, t.Id, category, amount));
    }

    /// <summary>Patrocínio semanal pelo prestígio: de US$ 8 mil a 30 mil (seção 8.3).</summary>
    public static double Sponsor(CareerContext ctx, double prestige)
    {
        var e = ctx.Config.Economy;
        return Economy.RoundTo(e.SponsorMin + (e.SponsorMax - e.SponsorMin) * Math.Clamp(prestige, 0, 100) / 100, 100);
    }

    /// <summary>Overall médio dos titulares (força do time para aceite e IA).</summary>
    public static double TeamStrength(CareerContext ctx, Domain.Career.Career c, Team t)
    {
        var starters = t.Starters.Where(id => id >= 0 && c.Players.ContainsKey(id)).ToList();
        if (starters.Count == 0) return 0;
        return starters.Select((id, i) => ctx.Overall(c.Players[id], Array.IndexOf(t.Starters, id) + 1)).Average();
    }
}
