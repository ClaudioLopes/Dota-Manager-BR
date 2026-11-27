using DotaManager.Domain.Career;
using DotaManager.Simulation.Players;
using DotaManager.Simulation.Random;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>
/// Segunda divisão jogável (DESIGN.md 8.6, fase 2). Existe só na região do time humano, com 8 times e liga em turno
/// e returno nas mesmas semanas da liga regional. Na virada, o campeão sobe e o último da liga regional cai; o último
/// da segunda divisão (se for da IA) dá lugar a um time novo. As outras regiões seguem trocando o último por um
/// time gerado.
/// </summary>
public static class SecondDivision
{
    public const int Division = 2;

    public static bool Exists(CareerState c, string region) => c.TeamsIn(region, Division).Any();

    /// <summary>
    /// Cria a divisão na região do humano se ainda não existe (carreiras novas e as salvas antes dela). RNG próprio:
    /// não muda o resto do mundo gerado com o mesmo seed.
    /// </summary>
    public static void Ensure(CareerContext ctx, CareerState c)
    {
        var region = c.Regions.First(r => r.Code == c.HumanTeam.Region);
        if (Exists(c, region.Code)) return;
        var rng = new SeededRandom(unchecked(c.Seed * 92_821 + 17));
        var names = c.Teams.Values.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < ctx.Config.World.TeamsPerRegion; i++) NewTeam(ctx, c, rng, region, names);
    }

    private static Team NewTeam(CareerContext ctx, CareerState c, IRandomSource rng, Region region, HashSet<string> names)
    {
        var w = ctx.Config.World;
        var generator = new PlayerGenerator(ctx.Meta, ctx.Archetypes, ctx.Names, ctx.ReservedNicks);
        var prestige = w.SecondDivisionPrestigeMin + (w.SecondDivisionPrestigeMax - w.SecondDivisionPrestigeMin) * rng.NextDouble();
        var team = WorldGenerator.CreateTeam(ctx, c, generator, rng, region,
            region.TalentModifier + w.SecondDivisionShift + rng.NextGaussian(0, w.TeamStrengthSpread / 2), prestige, names);
        team.Division = Division;
        c.CircuitPoints[team.Id] = 0;
        return team;
    }

    /// <summary>A liga da segunda divisão foi jogada nesta temporada (carreira antiga ganha a divisão sem jogos).</summary>
    public static bool Played(CareerState c, string region) =>
        c.Fixtures.Any(f => f.Season == c.Season && f.Tournament == TournamentType.SegundaDivisao && f.Region == region && f.Played);

    /// <summary>Semana do fim da liga regional: prêmios e título da segunda divisão.</summary>
    public static void CloseSeason(CareerContext ctx, CareerState c, Action<Team, string, double> payPrize)
    {
        var prizes = ctx.Config.Economy.SecondDivisionPrizes;
        foreach (var region in c.Regions.Where(r => Played(c, r.Code)))
        {
            var order = Competition.Standings(c, region.Code, Division).Select(r => r.TeamId).ToList();
            for (var i = 0; i < order.Count && i < prizes.Length; i++)
                if (c.Teams.TryGetValue(order[i], out var t)) payPrize(t, "Prêmio da segunda divisão", prizes[i]);
            var champion = c.Teams[order[0]];
            champion.Titles++;
            c.Champions.Add(new ChampionEntry(c.Season, $"Segunda divisão {region.Code}", champion.Id));
            if (champion.IsHuman) c.Message(InboxKind.Resultado, "Campeões da segunda divisão!", "O time sobe para a liga regional na virada da temporada.");
            else if (c.HumanTeam.Region == region.Code && c.HumanTeam.Division == Division)
                c.Message(InboxKind.Resultado, $"{champion.Name} é campeão da segunda divisão", "Só o campeão sobe.");
        }
    }

    /// <summary>
    /// Virada: o último da liga regional troca de lugar com o campeão da segunda divisão. Retorna false se a região
    /// não tem segunda divisão jogada (aí vale a regra antiga, com time gerado).
    /// </summary>
    public static bool Swap(CareerContext ctx, CareerState c, Region region, IRandomSource rng)
    {
        if (!Played(c, region.Code)) return false;
        var b = ctx.Config.Board;
        var d1 = Competition.Standings(c, region.Code);
        var d2 = Competition.Standings(c, region.Code, Division);
        var down = c.Teams[d1[^1].TeamId];
        var up = c.Teams[d2[0].TeamId];
        var bottom = c.Teams[d2[^1].TeamId];

        down.Division = Division;
        up.Division = 1;
        Board.AddPrestige(down, b.PrestigeRelegated);
        Board.AddPrestige(up, b.PrestigePromoted);
        if (down.IsHuman) c.Message(InboxKind.Diretoria, "Rebaixados para a segunda divisão",
            "Último lugar da liga regional. Na próxima temporada, só o título da segunda divisão traz o time de volta.");
        else if (up.IsHuman) c.Message(InboxKind.Diretoria, "De volta à liga regional", $"{down.Name} cai no lugar do time.");
        else if (c.HumanTeam.Region == region.Code)
            c.Message(InboxKind.Geral, $"{down.Name} rebaixado", $"{up.Name} sobe da segunda divisão.");

        // O último da segunda divisão sai do cenário (se for da IA) e entra um time novo.
        if (!bottom.IsHuman && bottom.Id != up.Id)
        {
            foreach (var pid in bottom.Roster) c.Contracts.Remove(pid);
            c.Teams.Remove(bottom.Id);
            c.CircuitPoints.Remove(bottom.Id);
            var names = c.Teams.Values.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fresh = NewTeam(ctx, c, rng, region, names);
            if (c.HumanTeam.Division == Division) c.Message(InboxKind.Geral, $"{fresh.Name} entra na segunda divisão", $"No lugar de {bottom.Name}.");
        }
        return true;
    }

    /// <summary>Posição do time na tabela da própria divisão (1 = primeiro).</summary>
    public static int Rank(CareerState c, Team t) =>
        Competition.Standings(c, t.Region, t.Division).Select(r => r.TeamId).ToList().IndexOf(t.Id) + 1;
}
