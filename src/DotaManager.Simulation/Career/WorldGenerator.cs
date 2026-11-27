using DotaManager.Domain.Calibration;
using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Players;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

public sealed record NewCareerOptions
{
    public int Seed { get; init; } = 1;
    public Difficulty Difficulty { get; init; } = Difficulty.Normal;
    /// <summary>Região escolhida pelo jogador (seção 8.6).</summary>
    public string Region { get; init; } = "SA";
    /// <summary>Nome do time do jogador; se vazio, assume um time gerado de força média.</summary>
    public string? TeamName { get; init; }
    public string? TeamTag { get; init; }
}

/// <summary>Cria a carreira: 6 regiões × 8 times, elencos, staff, contratos e agentes livres.</summary>
public static class WorldGenerator
{
    public static CareerState Create(CareerContext ctx, NewCareerOptions options)
    {
        var cfg = ctx.Config;
        var rng = new SeededRandom(options.Seed);
        var c = new CareerState
        {
            Seed = options.Seed,
            Difficulty = options.Difficulty,
            MetaPatch = ctx.Meta.Patch,
            BoardConfidence = cfg.Board.StartConfidence,
            Regions = cfg.World.Regions.Select(r => new Region(r.Code, r.Name, r.TalentModifier)).ToList(),
        };
        var generator = new PlayerGenerator(ctx.Meta, ctx.Archetypes, ctx.Names, ctx.ReservedNicks);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var region in c.Regions)
        {
            var shifts = Enumerable.Range(0, cfg.World.TeamsPerRegion)
                .Select(_ => region.TalentModifier + rng.NextGaussian(0, cfg.World.TeamStrengthSpread))
                .OrderByDescending(x => x).ToList();
            for (var rank = 0; rank < shifts.Count; rank++)
            {
                // Prestígio pela força relativa na região e pela força da região.
                var prestige = Math.Clamp(78 - rank * 8 + region.TalentModifier * 10 + rng.NextGaussian(0, 5), 5, 95);
                CreateTeam(ctx, c, generator, rng, region, shifts[rank], prestige, usedNames);
            }
            for (var i = 0; i < cfg.World.FreeAgentsPerRegion; i++)
                AddPlayer(c, generator.Generate(rng, new GenerationOptions { Region = region.Code, QualityShift = region.TalentModifier - 1.5 }));
        }

        // Time do jogador: o 5º de força da região escolhida (meio da tabela), renomeado se pedido.
        var human = c.TeamsIn(options.Region).OrderByDescending(t => t.Prestige).ElementAt(Math.Min(4, cfg.World.TeamsPerRegion - 1));
        human.IsHuman = true;
        if (!string.IsNullOrWhiteSpace(options.TeamName))
        {
            human.Name = options.TeamName;
            // Sem tag informada, deriva das iniciais do novo nome (a do nome gerado não faria sentido).
            human.Tag = string.Concat(options.TeamName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0])));
            if (human.Tag.Length < 2) human.Tag = options.TeamName[..Math.Min(3, options.TeamName.Length)].ToUpperInvariant();
        }
        if (!string.IsNullOrWhiteSpace(options.TeamTag)) human.Tag = options.TeamTag;
        human.Cash = options.Difficulty switch
        {
            Difficulty.Facil => cfg.Economy.StartingCashFacil,
            Difficulty.Dificil => cfg.Economy.StartingCashDificil,
            _ => cfg.Economy.StartingCashNormal,
        };
        c.HumanTeamId = human.Id;
        c.Goal = Board.GoalFor(human.Prestige);

        foreach (var t in c.Teams.Values) c.CircuitPoints[t.Id] = 0;
        SecondDivision.Ensure(ctx, c);
        Competition.ScheduleSeason(ctx, c);
        c.Message(InboxKind.Diretoria, $"Bem-vindo à {human.Name}",
            $"A diretoria espera: {Board.Describe(c.Goal)}. Caixa inicial: US$ {human.Cash:N0}.");
        Sponsors.Offer(ctx, c);
        return c;
    }

    public static Team CreateTeam(CareerContext ctx, CareerState c, PlayerGenerator generator, IRandomSource rng,
        Region region, double shift, double prestige, HashSet<string> usedNames)
    {
        var cfg = ctx.Config;
        var name = UniqueName(cfg, rng, usedNames);
        var team = new Team
        {
            Id = c.NextTeamId++,
            Name = name,
            Tag = string.Concat(name.Split(' ').Select(w => w[0])).ToUpperInvariant() + (char)('A' + rng.Next(0, 26)),
            Region = region.Code,
            Prestige = Math.Round(prestige, 1),
            Teamplay = 40 + 30 * rng.NextDouble(),
            MetaFamiliarity = 55 + 25 * rng.NextDouble(),
            AiProfile = (AiTrainingProfile)rng.Next(0, 3),
            Cash = cfg.Economy.AiStartingCashBase + prestige * cfg.Economy.AiStartingCashPerPrestige,
        };
        team.WeeklySponsor = Economy.Sponsor(ctx, team.Prestige);
        if (ctx.Styles is { Profiles.Count: > 0 } styles)
        {
            var style = styles.Profiles[rng.Next(0, styles.Profiles.Count)];
            team.Style = style.EventWeights;
            team.StyleLabel = style.Label;
        }
        var q = Math.Clamp(10 + shift * 2 + rng.NextGaussian(0, 2), 4, 19);
        team.Coach = new Coach
        {
            Name = $"{Pick(rng, ctx.Names.Regions[region.Code].FirstNames)} {Pick(rng, ctx.Names.Regions[region.Code].LastNames)}",
            Quality = Math.Round(q, 1),
            Draft = Math.Round(Math.Clamp(q + rng.NextGaussian(0, 2), 3, 20), 1),
            PeopleManagement = Math.Round(Math.Clamp(10 + rng.NextGaussian(0, 3), 3, 20), 1),
            WeeklySalary = Economy.RoundTo(cfg.Economy.CoachSalaryMin + (cfg.Economy.CoachSalaryMax - cfg.Economy.CoachSalaryMin) * (q - 4) / 15, 100),
        };
        c.Teams[team.Id] = team;

        for (var pos = 1; pos <= 5; pos++)
        {
            var p = AddPlayer(c, generator.Generate(rng, new GenerationOptions { Position = pos, Region = region.Code, QualityShift = shift }));
            Sign(ctx, c, team, p, ContractRole.Titular, c.Season + rng.Next(0, 3));
            team.Starters[pos - 1] = p.Id;
        }
        for (var r = 0; r < cfg.World.ReservesPerTeam; r++)
        {
            var p = AddPlayer(c, generator.Generate(rng, new GenerationOptions { Region = region.Code, QualityShift = shift - 1 }));
            Sign(ctx, c, team, p, ContractRole.Reserva, c.Season + rng.Next(0, 2));
        }
        team.CaptainId = team.Starters.MaxBy(id => c.Players[id].Attributes[Attribute.DraftIq] + c.Players[id].Attributes[Attribute.Leadership]);
        team.Training = AiManager.PlanFor(team.AiProfile, 0);

        // Contratos antigos foram negociados dentro do orçamento: a folha inicial cabe no teto semanal do time.
        var budget = Economy.WeeklyBudget(ctx, c, team);
        var expenses = Economy.WeeklyExpenses(c, team);
        if (expenses > budget)
        {
            var coach = team.Coach?.WeeklySalary ?? 0;
            var scale = Math.Max(0.4, (budget - coach) / Math.Max(1, expenses - coach));
            foreach (var id in team.Roster)
                c.Contracts[id].WeeklySalary = Math.Max(ctx.Config.Economy.SalaryBase, Economy.RoundTo(c.Contracts[id].WeeklySalary * scale, 10));
        }
        return team;
    }

    public static Player AddPlayer(CareerState c, Player p)
    {
        p.Id = c.NextPlayerId++;
        c.Players[p.Id] = p;
        return p;
    }

    public static Contract Sign(CareerContext ctx, CareerState c, Team team, Player p, ContractRole role, int endSeason, double? salary = null)
    {
        var contract = new Contract
        {
            PlayerId = p.Id,
            TeamId = team.Id,
            WeeklySalary = salary ?? Economy.SalaryDemand(ctx, p),
            EndSeason = Math.Max(c.Season, endSeason),
            ReleaseClause = Economy.RoundTo(Economy.MarketValue(ctx, p) * 2, 1000),
            PromisedRole = role,
        };
        c.Contracts[p.Id] = contract;
        if (!team.Roster.Contains(p.Id)) team.Roster.Add(p.Id);
        return contract;
    }

    private static string UniqueName(Config.CareerConfig cfg, IRandomSource rng, HashSet<string> used)
    {
        for (var i = 0; i < 500; i++)
        {
            var name = $"{Pick(rng, cfg.World.TeamNameFirst)} {Pick(rng, cfg.World.TeamNameSecond)}";
            if (used.Add(name)) return name;
        }
        var fallback = $"{Pick(rng, cfg.World.TeamNameFirst)} {Pick(rng, cfg.World.TeamNameSecond)} {used.Count}";
        used.Add(fallback);
        return fallback;
    }

    private static string Pick(IRandomSource rng, string[] items) => items[rng.Next(0, items.Length)];
}
