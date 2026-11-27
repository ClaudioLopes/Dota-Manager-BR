using System.Diagnostics;
using DotaManager.Domain.Career;
using DotaManager.Simulation.Career;

/// <summary>
/// Critério de saída da Fase 3 (DESIGN.md 10.1): N temporadas seguidas sem intervenção, sem exceção, com economia
/// estável (nenhum time da IA falido ou com caixa infinito).
/// </summary>
public static class CareerRun
{
    /// <summary>Falido: caixa abaixo disto no fim da temporada, ou negativo por mais semanas seguidas que o limite.</summary>
    public const double BrokeCash = -150_000;
    public const int BrokeWeeks = 8;
    /// <summary>Caixa "infinito": acima disto, ou crescendo sem parar (o dobro de uma temporada para a outra acima de 2M).</summary>
    public const double RichCash = 4_000_000;
    public const double GrowingCash = 2_500_000;

    public static bool Run(CareerContext ctx, int seasons, int seed, string region, string? watch = null)
    {
        var sw = Stopwatch.StartNew();
        var c = WorldGenerator.Create(ctx, new NewCareerOptions { Seed = seed, Region = region });
        Console.WriteLine($"Carreira: seed {seed}, {c.Teams.Count} times em {c.Regions.Count} regiões, {c.Players.Count} jogadores. " +
                          $"Time humano: {c.HumanTeam.Name} ({c.HumanTeam.Region}), meta: {Board.Describe(c.Goal)}.");
        var ok = true;
        var weekTimes = new List<double>();
        var previousCash = c.Teams.Values.ToDictionary(t => t.Id, t => t.Cash);
        var maxNegativeStreak = new Dictionary<int, int>();
        var history = new Dictionary<int, List<double>>();
        var medians = new List<double>();

        for (var s = 0; s < seasons; s++)
        {
            var seasonNumber = c.Season;
            var transfersBefore = c.Transfers.Count;
            var playersBefore = c.Players.Keys.ToHashSet();
            while (c.Season == seasonNumber)
            {
                var weekWatch = Stopwatch.StartNew();
                try
                {
                    CareerEngine.AdvanceWeek(ctx, c, new AdvanceOptions { Autopilot = true, NarrateHuman = false });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"FALHA: exceção na temporada {c.Season}, semana {c.Week}: {ex}");
                    return false;
                }
                weekTimes.Add(weekWatch.Elapsed.TotalMilliseconds);
                foreach (var t in c.Teams.Values)
                    maxNegativeStreak[t.Id] = Math.Max(maxNegativeStreak.GetValueOrDefault(t.Id), t.WeeksNegativeCash);
            }

            var ai = c.Teams.Values.Where(t => !t.IsHuman).ToList();
            var cash = ai.Select(t => t.Cash).OrderBy(x => x).ToList();
            var broke = ai.Where(t => t.Cash < BrokeCash || maxNegativeStreak.GetValueOrDefault(t.Id) >= BrokeWeeks).ToList();
            // Caixa infinito: acima do teto absoluto, ou crescendo em todas as temporadas até agora e já alto.
            foreach (var t in c.Teams.Values)
            {
                if (!history.TryGetValue(t.Id, out var h)) history[t.Id] = h = [];
                h.Add(t.Cash);
            }
            // Bolada de TI (US$ 1,5 mi) é pontual; infinito é passar do teto ou crescer 4 temporadas seguidas.
            var rich = ai.Where(t => t.Cash > RichCash
                || (t.Cash > GrowingCash && history[t.Id].Count >= 5
                    && history[t.Id].TakeLast(5).Zip(history[t.Id].TakeLast(5).Skip(1)).All(x => x.Second > x.First))).ToList();
            medians.Add(cash[cash.Count / 2]);
            var retired = playersBefore.Count(id => !c.Players.ContainsKey(id));
            var champions = c.Champions.Where(x => x.Season == seasonNumber).ToList();
            var ti = champions.FirstOrDefault(x => x.Tournament == "The International");
            var human = c.HumanTeam;

            Console.WriteLine($"\n=== Temporada {seasonNumber} ===");
            Console.WriteLine($"  Campeão do TI: {(ti is not null && c.Teams.TryGetValue(ti.TeamId, out var tiTeam) ? $"{tiTeam.Name} ({tiTeam.Region})" : "—")}");
            Console.WriteLine("  Campeões regionais: " + string.Join(", ", champions.Where(x => x.Tournament.StartsWith("Liga"))
                .Select(x => $"{x.Tournament[5..]} {(c.Teams.TryGetValue(x.TeamId, out var t) ? t.Name : "(rebaixado)")}")));
            Console.WriteLine($"  Humano ({human.Name}): confiança {c.BoardConfidence:0}, caixa US$ {human.Cash:N0}, prestígio {human.Prestige:0}");
            Console.WriteLine($"  Caixa da IA: mín US$ {cash[0]:N0}, mediana US$ {cash[cash.Count / 2]:N0}, máx US$ {cash[^1]:N0}");
            Console.WriteLine($"  Transferências: {c.Transfers.Count - transfersBefore}, aposentadorias: {retired}, agentes livres: {c.FreeAgents.Count()}");
            var flows = c.Finance.Where(f => f.Season == seasonNumber).GroupBy(f => f.Category)
                .Select(g => $"{g.Key} {g.Sum(x => x.Amount) / c.Teams.Count / 1000:+0;-0} mil").ToList();
            Console.WriteLine($"  Fluxo médio por time: {string.Join(", ", flows)}");
            var seasonTransfers = c.Transfers.Skip(transfersBefore).ToList();
            var faSalary = seasonTransfers.Where(t => t.FromTeam == 0 && t.ToTeam > 0).Sum(t => t.Salary) / c.Teams.Count;
            var buySalary = seasonTransfers.Where(t => t.FromTeam > 0 && t.ToTeam > 0).Sum(t => t.Salary) / c.Teams.Count;
            var overBudget = c.Teams.Values.Count(t => Economy.WeeklyExpenses(c, t) > Economy.WeeklyBudget(ctx, c, t) * 1.15);
            Console.WriteLine($"  Folha nova por time: agentes livres US$ {faSalary:N0}/sem, compras US$ {buySalary:N0}/sem; " +
                              $"teto médio US$ {c.Teams.Values.Average(t => Economy.WeeklyBudget(ctx, c, t)):N0}; times 15% acima do teto: {overBudget}");
            var byOrigin = c.Contracts.Values.GroupBy(k => k.Origin)
                .Select(g => $"{g.Key} {g.Count()} × US$ {g.Average(k => k.WeeklySalary):N0}").ToList();
            Console.WriteLine($"  Contratos por origem: {string.Join(", ", byOrigin)}");
            var payroll = c.Teams.Values.Average(t => Economy.WeeklyExpenses(c, t));
            Console.WriteLine($"  Folha média semanal US$ {payroll:N0} vs patrocínio médio US$ {c.Teams.Values.Average(t => t.WeeklySponsor):N0}; idade média {c.Players.Values.Where(p => c.Contracts.ContainsKey(p.Id)).Average(p => p.Age):0.0}");
            Console.WriteLine($"  Overall médio dos titulares: {c.Teams.Values.Average(t => Economy.TeamStrength(ctx, c, t)):0.00}");
            Console.WriteLine($"  Elencos: mín {c.Teams.Values.Min(t => t.Roster.Count)}, máx {c.Teams.Values.Max(t => t.Roster.Count)} jogadores");
            if (watch is not null && c.Teams.Values.FirstOrDefault(t => t.Name == watch) is { } w)
            {
                Console.WriteLine($"  [watch] {w.Name}: caixa US$ {w.Cash:N0}, patrocínio {w.WeeklySponsor:N0}, prestígio {w.Prestige:0}, " +
                                  $"folha {Economy.WeeklyExpenses(c, w):N0}, teto {Economy.WeeklyBudget(ctx, c, w):N0}, coach {w.Coach?.WeeklySalary:N0}");
                foreach (var id in w.Roster)
                {
                    var p = c.Players[id];
                    var k = c.Contracts.GetValueOrDefault(id);
                    Console.WriteLine($"     {p.Nick,-14} pos{p.Position} ov {ctx.Overall(p):0.0} idade {p.Age} salário {k?.WeeklySalary:N0} até T{k?.EndSeason} ({k?.Origin}) " +
                                      $"pede {Economy.SalaryDemand(ctx, p):N0} titular {w.Starters.Contains(id)}");
                }
                var teamFlows = c.Finance.Where(f => f.Season == seasonNumber && f.TeamId == w.Id).GroupBy(f => f.Category)
                    .Select(g => $"{g.Key} {g.Sum(x => x.Amount) / 1000:+0;-0} mil");
                Console.WriteLine($"     fluxo: {string.Join(", ", teamFlows)}");
            }
            if (broke.Count > 0)
            {
                ok = false;
                Console.WriteLine("  FALHA: times falidos: " + string.Join(", ", broke.Select(t => $"{t.Name} US$ {t.Cash:N0} ({maxNegativeStreak.GetValueOrDefault(t.Id)} sem. negativo)")));
            }
            if (rich.Count > 0)
            {
                ok = false;
                Console.WriteLine("  FALHA: caixa sem limite: " + string.Join(", ", rich.Select(t => $"{t.Name} US$ {t.Cash:N0}")));
            }
            if (c.Teams.Values.Any(t => t.Roster.Count < ctx.Config.Economy.RosterMin || t.Roster.Count > ctx.Config.Economy.RosterMax))
            {
                ok = false;
                Console.WriteLine("  FALHA: elenco fora de 5–7 jogadores");
            }
            previousCash = c.Teams.Values.ToDictionary(t => t.Id, t => t.Cash);
            maxNegativeStreak.Clear();
        }

        Console.WriteLine($"\nMediana do caixa da IA por temporada: {string.Join(" → ", medians.Select(m => $"US$ {m / 1000:N0} mil"))}");
        Console.WriteLine($"Semana: média {weekTimes.Average():0} ms, máx {weekTimes.Max():0} ms (meta < 2.000 ms). Total {sw.Elapsed.TotalSeconds:0.0} s.");
        if (weekTimes.Max() > 2000) Console.WriteLine("  ATENÇÃO: alguma semana passou de 2 s");
        Console.WriteLine(ok ? "Carreira estável." : "Carreira com problemas.");
        return ok;
    }
}
