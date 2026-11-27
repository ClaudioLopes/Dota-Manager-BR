using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Players;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>Virada de temporada (seção 2, semanas 26–28; seção 4.5; seção 8.6).</summary>
public static class OffSeason
{
    private static readonly Attribute[] Mechanical = [Attribute.LastHit, Attribute.Mechanics, Attribute.Positioning, Attribute.Reaction];

    public static void Rollover(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        Sponsors.Settle(ctx, c);
        Board.EvaluateSeason(ctx, c);
        Relegation(ctx, c, rng);

        var next = c.Season + 1;
        // Contratos que acabaram: jogador vira agente livre.
        foreach (var (pid, k) in c.Contracts.Where(kv => kv.Value.EndSeason < next).ToList())
        {
            var team = c.Teams[k.TeamId];
            c.Contracts.Remove(pid);
            team.Roster.Remove(pid);
            for (var i = 0; i < 5; i++) if (team.Starters[i] == pid) team.Starters[i] = -1;
            if (team.IsHuman) c.Message(InboxKind.Contrato, $"{c.Players[pid].Nick} saiu ao fim do contrato", "Agora é agente livre.");
        }

        AgeAndRetire(ctx, c, rng);
        PruneFreeAgents(ctx, c, rng);
        Newgens(ctx, c, rng);
        Scouting.Prune(c);
        // Ninguém começa a temporada com elenco incompleto: a IA (e o humano, com aviso) repõe pelo mercado.
        foreach (var t in c.Teams.Values.OrderBy(t => t.Id)) AiManager.FillRoster(ctx, c, t, rng, target: t.IsHuman ? 5 : 6);

        foreach (var t in c.Teams.Values)
        {
            t.Prestige += (40 - t.Prestige) * ctx.Config.Board.PrestigeRegression;
            t.WeeklySponsor = Economy.Sponsor(ctx, t.Prestige);
            t.LastSeasonTiPlacement = c.TiPlacement.GetValueOrDefault(t.Id, 0);
        }

        // A carreira salva não pode crescer sem fim: guarda 2 temporadas de relatórios e de finanças da IA.
        c.MatchReports.RemoveAll(r => r.Season < next - 1);
        c.Finance.RemoveAll(f => f.Season < next - 1 && f.TeamId != c.HumanTeamId);
        c.Fixtures.RemoveAll(f => f.Season < next - 2);

        c.Season = next;
        c.Week = 1;
        c.TiTeams.Clear();
        c.TiPlacement.Clear();
        c.CircuitPoints = c.Teams.Keys.ToDictionary(id => id, _ => 0.0);
        c.Goal = c.HumanTeam.Division == SecondDivision.Division ? SeasonGoal.SubirDeDivisao : Board.GoalFor(c.HumanTeam.Prestige);
        Competition.ScheduleSeason(ctx, c);
        c.Message(InboxKind.Diretoria, $"Temporada {c.Season}", $"Meta da diretoria: {Board.Describe(c.Goal)}.");
        Sponsors.Offer(ctx, c);
    }

    /// <summary>
    /// O último de cada região troca de lugar com um time gerado da segunda divisão (seção 8.6). O time humano não
    /// cai (a segunda divisão jogável está fora do MVP): se terminar em último, a diretoria pune em dobro.
    /// </summary>
    public static void Relegation(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        var generator = new PlayerGenerator(ctx.Meta, ctx.Archetypes, ctx.Names, ctx.ReservedNicks);
        var names = c.Teams.Values.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        SecondDivision.Ensure(ctx, c);
        foreach (var region in c.Regions)
        {
            if (SecondDivision.Swap(ctx, c, region, rng)) continue;
            var last = Competition.Standings(c, region.Code)[^1].TeamId;
            var team = c.Teams[last];
            if (team.IsHuman)
            {
                Board.AdjustConfidence(c, ctx.Config.Board.GoalMissed, "Último lugar da liga regional.");
                continue;
            }
            foreach (var pid in team.Roster) c.Contracts.Remove(pid);
            c.Teams.Remove(last);
            c.CircuitPoints.Remove(last);
            var promoted = WorldGenerator.CreateTeam(ctx, c, generator, rng, region,
                region.TalentModifier + ctx.Config.World.PromotedTeamShift, 25 + 10 * rng.NextDouble(), names);
            if (c.HumanTeam.Region == region.Code)
                c.Message(InboxKind.Geral, $"{team.Name} rebaixado", $"{promoted.Name} sobe da segunda divisão.");
        }
    }

    /// <summary>Evolução anual por idade (seção 4.5) e aposentadoria.</summary>
    public static void AgeAndRetire(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        var a = ctx.Config.Aging;
        foreach (var p in c.Players.Values.ToList())
        {
            p.Age++;
            var (mech, tac) = p.Age switch
            {
                <= 21 => (a.MechanicalUpTo21, a.TacticalUpTo21),
                <= 26 => (a.Mechanical22To26, a.Tactical22To26),
                <= 29 => (a.Mechanical27To29, a.Tactical27To29),
                _ => (a.Mechanical30PlusMin + (a.Mechanical30PlusMax - a.Mechanical30PlusMin) * rng.NextDouble(), 0),
            };
            foreach (var attr in PlayerAttributes.All)
            {
                var delta = Mechanical.Contains(attr) ? mech : tac;
                // Crescimento para no potencial; queda não.
                if (delta > 0) delta = Math.Min(delta, Math.Max(0, p.Potential - p.Attributes[attr]));
                p.Attributes[attr] += delta;
            }

            var overall = ctx.Overall(p);
            var chance = p.Age < a.RetirementStartAge ? 0 : a.RetirementBaseChance + a.RetirementChancePerYear * (p.Age - a.RetirementStartAge);
            if (overall < a.RetirementOverallBelow && p.Age >= 20) chance = 1;
            if (rng.NextDouble() >= chance) continue;

            if (c.Contracts.TryGetValue(p.Id, out var k) && c.Teams.TryGetValue(k.TeamId, out var team))
            {
                team.Roster.Remove(p.Id);
                for (var i = 0; i < 5; i++) if (team.Starters[i] == p.Id) team.Starters[i] = -1;
                if (team.IsHuman) c.Message(InboxKind.Geral, $"{p.Nick} se aposentou", $"Aos {p.Age} anos.");
            }
            c.Contracts.Remove(p.Id);
            c.Players.Remove(p.Id);
            c.RecentPerformance.Remove(p.Id);
        }
    }

    /// <summary>
    /// Agente livre que ninguém quis deixa o cenário pro: o mercado fica em até 1,5× o tamanho-alvo,
    /// saindo primeiro os piores (overall baixo e mais velhos).
    /// </summary>
    public static void PruneFreeAgents(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        var max = (int)(ctx.Config.World.FreeAgentsPerRegion * c.Regions.Count * 1.5);
        var free = c.FreeAgents.OrderBy(p => ctx.Overall(p) - Math.Max(0, p.Age - 24) * 0.3 + rng.NextDouble() * 0.5).ToList();
        foreach (var p in free.Take(Math.Max(0, free.Count - max)))
        {
            c.Players.Remove(p.Id);
            c.RecentPerformance.Remove(p.Id);
        }
    }

    /// <summary>Repõe o mercado com novos talentos (mais jovens, potencial alto), por região.</summary>
    public static void Newgens(CareerContext ctx, CareerState c, IRandomSource rng)
    {
        var generator = new PlayerGenerator(ctx.Meta, ctx.Archetypes, ctx.Names, ctx.ReservedNicks);
        // O mercado precisa cobrir as vagas abertas (aposentadorias, contratos encerrados) e ainda sobrar o tamanho-alvo.
        var openSlots = c.Teams.Values.Sum(t => Math.Max(0, 6 - t.Roster.Count));
        var target = ctx.Config.World.FreeAgentsPerRegion * c.Regions.Count + openSlots;
        // Jogador com contrato vencido conta como agente livre, mas costuma pedir caro: sem novatos suficientes, quem
        // completa o elenco por último só encontra veteranos de US$ 4 mil+ e estoura a folha. Garante uma oferta
        // mínima de baratos (salário até CheapFreeAgentSalary) para cobrir as vagas abertas com folga.
        var cheapLine = ctx.Config.World.CheapFreeAgentSalary;
        var cheap = c.FreeAgents.Count(p => Economy.SalaryDemand(ctx, p) <= cheapLine);
        var cheapTarget = openSlots + ctx.Config.World.FreeAgentsPerRegion * c.Regions.Count / 2;
        var missing = Math.Max(target - c.FreeAgents.Count(), cheapTarget - cheap);
        for (var i = 0; i < missing; i++)
        {
            var region = c.Regions[i % c.Regions.Count];
            var prodigy = rng.NextDouble() < 0.35;
            var p = generator.Generate(rng, new GenerationOptions
            {
                Region = region.Code,
                QualityShift = region.TalentModifier - ctx.Config.World.NewgenShiftPenalty,
                ArchetypeId = prodigy ? "prodigio" : null,
            });
            WorldGenerator.AddPlayer(c, p);
        }
    }
}
