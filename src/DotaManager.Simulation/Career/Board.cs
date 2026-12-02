using DotaManager.Domain.Career;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>Diretoria (seção 2) e prestígio (seção 8.5).</summary>
public static class Board
{
    /// <summary>Meta da temporada pela faixa de prestígio.</summary>
    public static SeasonGoal GoalFor(double prestige) => prestige switch
    {
        < 30 => SeasonGoal.NaoSerRebaixado,
        < 50 => SeasonGoal.Top4Liga,
        < 70 => SeasonGoal.ClassificarTi,
        < 85 => SeasonGoal.Top8Ti,
        _ => SeasonGoal.VencerTi,
    };

    public static string Describe(SeasonGoal g) => g switch
    {
        SeasonGoal.NaoSerRebaixado => "não ser rebaixado",
        SeasonGoal.Top4Liga => "terminar no top 4 da liga regional",
        SeasonGoal.ClassificarTi => "classificar para o The International",
        SeasonGoal.Top8Ti => "chegar ao top 8 do The International",
        SeasonGoal.SubirDeDivisao => "ser campeão da segunda divisão e subir",
        _ => "vencer o The International",
    };

    /// <summary>O melhor nível de meta que o time atingiu na temporada (ou null se foi rebaixado).</summary>
    public static SeasonGoal? Achieved(CareerState c, int teamId)
    {
        if (c.TiPlacement.TryGetValue(teamId, out var place))
            return place == 1 ? SeasonGoal.VencerTi : place <= 8 ? SeasonGoal.Top8Ti : SeasonGoal.ClassificarTi;
        var team = c.Teams[teamId];
        if (team.Division != 1) return null;
        var standings = Competition.Standings(c, team.Region);
        var rank = standings.Select(r => r.TeamId).ToList().IndexOf(teamId) + 1;
        if (rank <= 4) return SeasonGoal.Top4Liga;
        return rank < standings.Count ? SeasonGoal.NaoSerRebaixado : null;
    }

    /// <summary>A meta foi cumprida? SubirDeDivisao = campeão da segunda divisão; as outras pela escala de Achieved.</summary>
    public static bool Met(CareerState c, SeasonGoal goal)
    {
        var team = c.HumanTeam;
        if (goal == SeasonGoal.SubirDeDivisao)
            return team.Division == SecondDivision.Division && SecondDivision.Played(c, team.Region) && SecondDivision.Rank(c, team) == 1;
        return Achieved(c, team.Id) is { } a && a >= goal;
    }

    /// <summary>Avalia a temporada do time humano e define a meta da próxima.</summary>
    public static void EvaluateSeason(CareerContext ctx, CareerState c)
    {
        var b = ctx.Config.Board;
        if (c.Goal == SeasonGoal.SubirDeDivisao)
        {
            var rank = SecondDivision.Rank(c, c.HumanTeam);
            var (d, v) = rank == 1 ? (b.GoalMet, "campeão da segunda divisão") : rank <= 4 ? (0.0, $"{rank}º na segunda divisão, sem acesso") : (b.GoalMissed, $"{rank}º na segunda divisão");
            AdjustConfidence(c, d, $"Temporada {c.Season}: {v}.");
            return;
        }
        var achieved = Achieved(c, c.HumanTeamId);
        double delta;
        string verdict;
        if (achieved is null || achieved < c.Goal) { delta = b.GoalMissed; verdict = "abaixo da meta"; }
        else if (achieved >= c.Goal + 2) { delta = b.GoalExceeded; verdict = "muito acima da meta"; }
        else { delta = b.GoalMet; verdict = "meta cumprida"; }
        AdjustConfidence(c, delta, $"Temporada {c.Season}: {verdict} ({Describe(c.Goal)}).");
    }

    public static void AdjustConfidence(CareerState c, double delta, string reason)
    {
        c.BoardConfidence = Math.Clamp(c.BoardConfidence + delta, 0, 100);
        c.Message(InboxKind.Diretoria, $"Diretoria: confiança {c.BoardConfidence:0} ({delta:+0;-0})", reason);
        if (c.BoardConfidence <= 0 && !c.Fired)
        {
            c.Fired = true;
            c.Message(InboxKind.Diretoria, "Você foi demitido",
                "A confiança da diretoria chegou a zero. Outros times da região querem você: veja as propostas no Painel.");
        }
    }

    public static void AddPrestige(Team t, double delta) => t.Prestige = Math.Clamp(t.Prestige + delta, 0, 100);
}
