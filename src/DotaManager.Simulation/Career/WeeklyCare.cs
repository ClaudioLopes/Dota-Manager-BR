using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;
using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Simulation.Career;

/// <summary>Treino (seção 5.1–5.2) e bem-estar semanal (seção 5.3–5.4).</summary>
public static class WeeklyCare
{
    private static readonly Dictionary<TrainingType, Attribute[]> Trains = new()
    {
        [TrainingType.LastHitMecanica] = [Attribute.LastHit, Attribute.Mechanics],
        [TrainingType.Laning] = [Attribute.Laning, Attribute.Reaction],
        [TrainingType.ReplayReview] = [Attribute.MapReading, Attribute.DecisionMaking],
        [TrainingType.TeamfightDrills] = [Attribute.Positioning, Attribute.Communication],
    };

    /// <summary>Δ = 0,12 × slots × f_idade × f_potencial × f_coach × f_fadiga × f_traço (seção 5.2).</summary>
    public static double Gain(CareerContext ctx, Player p, Attribute a, int slots, Coach? coach, bool mentorInTeam)
    {
        var t = ctx.Config.Training;
        var fAge = p.Age <= 21 ? t.AgeFactorUpTo21 : p.Age <= 26 ? t.AgeFactor22To26 : p.Age <= 29 ? t.AgeFactor27To29 : t.AgeFactor30Plus;
        var fPot = Math.Clamp((p.Potential - p.Attributes[a]) / 10, 0, 1);
        var fCoach = 0.8 + (coach?.Quality ?? 5) / 50;
        var fFatigue = p.Fatigue < 50 ? 1.0 : p.Fatigue < 75 ? t.FatigueFactorMid : t.FatigueFactorHigh;
        var fTrait = (p.Has(Trait.Profissional) ? t.ProfessionalMultiplier : 1) * (mentorInTeam && p.Age < 20 ? t.MentorMultiplier : 1);
        return t.GainPerSlot * slots * fAge * fPot * fCoach * fFatigue * fTrait;
    }

    public static void Train(CareerContext ctx, CareerState c, Team team, IRandomSource rng, WeekState week)
    {
        var t = ctx.Config.Training;
        var plan = team.Training;
        var players = team.Roster.Where(c.Players.ContainsKey).Select(id => c.Players[id]).ToList();
        var mentor = players.Any(p => p.Has(Trait.Mentor));

        foreach (var p in players)
        {
            if (c.Unavailable.ContainsKey(p.Id)) continue;
            double fatigue = 0, rest = 0;
            foreach (var (type, slots) in plan.Slots)
            {
                if (slots <= 0) continue;
                if (Trains.TryGetValue(type, out var attrs))
                    foreach (var a in attrs) p.Attributes[a] += Gain(ctx, p, a, slots, team.Coach, mentor);
                if (type == TrainingType.PoolDeHeroi)
                {
                    // Treina o herói do pool com menor domínio entre os 5 melhores para o meta.
                    var focus = p.HeroPool.OrderByDescending(h => PowerOf(ctx, h.HeroId)).Take(5).MinBy(h => h.Mastery);
                    if (focus is not null)
                    {
                        var perSlot = t.MasteryPerSlotMin + (t.MasteryPerSlotMax - t.MasteryPerSlotMin) * rng.NextDouble();
                        focus.Mastery = Math.Min(100, focus.Mastery + perSlot * slots * (p.Has(Trait.Versatil) ? 1.5 : 1));
                        week.TrainedHeroes.Add(WeekState.Key(p.Id, focus.HeroId));
                    }
                }
                if (type == TrainingType.Scrim)
                {
                    foreach (var a in new[] { Attribute.DecisionMaking, Attribute.Composure })
                        p.Attributes[a] += Gain(ctx, p, a, slots, team.Coach, mentor) * t.ScrimGainFactor;
                    // Titular joga a scrim com o herói que mais domina.
                    if (team.Starters.Contains(p.Id) && p.HeroPool.MaxBy(h => h.Mastery) is { } main)
                    {
                        main.Mastery = Math.Min(100, main.Mastery + t.ScrimMasteryPerSlot * slots);
                        week.TrainedHeroes.Add(WeekState.Key(p.Id, main.HeroId));
                    }
                }
                if (type == TrainingType.EstrategiaDraft && p.Id == team.CaptainId)
                    p.Attributes[Attribute.DraftIq] += t.DraftIqPerDraftSlot * slots * Math.Clamp((p.Potential + 2 - p.Attributes[Attribute.DraftIq]) / 10, 0, 1);
                if (type == TrainingType.Descanso)
                {
                    rest += t.RestFatigue * slots;
                    p.Morale = Math.Clamp(p.Morale + t.RestMorale * slots, 0, 100);
                }
                else fatigue += t.FatiguePerSlot.GetValueOrDefault(type) * slots;
            }
            // Profissional: a fadiga do treino sobe 10% mais devagar (seção 4.3); o descanso não muda.
            if (p.Has(Trait.Profissional)) fatigue *= t.ProfessionalFatigueMultiplier;
            p.Fatigue = Math.Clamp(p.Fatigue + fatigue + rest, 0, 100);
        }

        team.Teamplay = Math.Clamp(team.Teamplay + t.TeamplayPerDrillSlot * plan.Of(TrainingType.TeamfightDrills), 0, 100);
        team.Teamplay = Math.Clamp(team.Teamplay + t.ScrimTeamplayPerSlot * plan.Of(TrainingType.Scrim), 0, 100);
        team.MetaFamiliarity = Math.Clamp(team.MetaFamiliarity + t.FamiliarityPerDraftSlot * plan.Of(TrainingType.EstrategiaDraft)
            + t.ScrimFamiliarityPerSlot * plan.Of(TrainingType.Scrim), 0, 100);
        if (plan.Of(TrainingType.Scouting) > 0) week.Scouted.Add(team.Id);
    }

    private static double PowerOf(CareerContext ctx, int heroId)
    {
        var i = ctx.Meta.IndexOf(heroId);
        return i < 0 ? 0 : ctx.Meta.Power[i];
    }

    /// <summary>Fim de semana: recuperação, burnout, moral, domínio, teamplay e promessas de contrato.</summary>
    public static void EndOfWeek(CareerContext ctx, CareerState c, IRandomSource rng, WeekState week)
    {
        var wb = ctx.Config.Wellbeing;
        var tr = ctx.Config.Training;

        foreach (var key in c.Unavailable.Keys.ToList())
            if (--c.Unavailable[key] <= 0) c.Unavailable.Remove(key);

        foreach (var team in c.Teams.Values)
        {
            var roster = team.Roster.Where(c.Players.ContainsKey).Select(id => c.Players[id]).ToList();
            var avgSalary = roster.Count == 0 ? 0 : roster.Average(p => c.Contracts.TryGetValue(p.Id, out var k) ? k.WeeklySalary : 0);
            var results = week.SeriesResults.GetValueOrDefault(team.Id) ?? [];
            var peopleFactor = 1 - 0.3 * ((team.Coach?.PeopleManagement ?? 10) - 10) / 10;

            foreach (var p in roster)
            {
                var moraleBefore = p.Morale;
                // Resultado da semana
                foreach (var r in results)
                    p.Morale += r > 0 ? wb.MoraleSeriesWin : wb.MoraleSeriesLoss * peopleFactor;

                var starter = team.Starters.Contains(p.Id);
                if (!starter && !c.Unavailable.ContainsKey(p.Id))
                    p.Morale += p.Has(Trait.EgoAlto) ? wb.MoraleReserveEgo : wb.MoraleReservePerWeek;

                if (c.Contracts.TryGetValue(p.Id, out var contract))
                {
                    if (contract.WeeklySalary < avgSalary * wb.LowSalaryRatio) p.Morale += wb.MoraleLowSalary;
                    if (contract.PromisedRole == ContractRole.Titular && !starter)
                    {
                        if (++contract.WeeksRoleBroken == wb.BrokenPromiseWeeks)
                        {
                            p.Morale += wb.MoraleBrokenPromise;
                            if (team.IsHuman) c.Message(InboxKind.Moral, $"{p.Nick} cobra a promessa de titular",
                                $"{p.Nick} está há {wb.BrokenPromiseWeeks} semanas no banco apesar do contrato de titular.");
                        }
                    }
                    else contract.WeeksRoleBroken = 0;
                }

                p.Morale += Math.Sign(wb.MoraleDriftTarget - p.Morale) * Math.Min(wb.MoraleDriftPerWeek, Math.Abs(wb.MoraleDriftTarget - p.Morale));
                p.Morale = Math.Clamp(p.Morale, 0, 100);

                // Fadiga: recuperação natural e burnout
                p.Fatigue = Math.Clamp(p.Fatigue - wb.FatigueRecoveryPerWeek, 0, 100);
                if (p.Fatigue >= wb.BurnoutThreshold && !c.Unavailable.ContainsKey(p.Id) && rng.NextDouble() < wb.BurnoutChance)
                {
                    c.Unavailable[p.Id] = wb.BurnoutWeeks;
                    p.Morale = Math.Clamp(p.Morale + wb.BurnoutMorale, 0, 100);
                    if (team.IsHuman) c.Message(InboxKind.Lesao, $"Burnout: {p.Nick} fora por {wb.BurnoutWeeks} semanas",
                        $"Fadiga em {p.Fatigue:0}. Escale um reserva ou contrate um stand-in.");
                }

                // Domínio cai sem jogar nem treinar o herói (seção 4.2)
                foreach (var h in p.HeroPool)
                {
                    if (week.PlayedHeroes.Contains(WeekState.Key(p.Id, h.HeroId)) || week.TrainedHeroes.Contains(WeekState.Key(p.Id, h.HeroId))) continue;
                    var floor = h.Mastery >= tr.MasteryFloorThreshold ? tr.MasteryFloor : 0;
                    h.Mastery = Math.Max(Math.Min(h.Mastery, Math.Max(floor, h.Mastery - tr.MasteryDecayPerWeek)), h.IsSignature ? 85 : 0);
                }

                // Só avisa quando a moral cruza o limite, não toda semana.
                if (team.IsHuman && p.Morale < wb.TransferRequestBelow && moraleBefore >= wb.TransferRequestBelow)
                    c.Message(InboxKind.Transferencia, $"{p.Nick} pede para sair", $"Moral em {p.Morale:0}.");
            }

            // Teamplay: semanas jogando juntos (só conta se o time jogou)
            if (results.Count > 0) team.Teamplay = Math.Clamp(team.Teamplay + tr.TeamplayPerWeekTogether, 0, 100);
        }
    }
}
