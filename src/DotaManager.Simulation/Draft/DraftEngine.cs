using DotaManager.Domain.Draft;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Meta;
using DotaManager.Simulation.Random;

namespace DotaManager.Simulation.Draft;

/// <summary>
/// Captain's Mode com heróis reais (DESIGN.md seção 6). O estado avança passo a passo: a IA decide
/// (<see cref="AiAct"/>) ou o manager decide no modo ao vivo (<see cref="Apply"/>), com <see cref="Suggest"/>
/// mostrando as 3 melhores opções.
/// </summary>
public sealed class DraftEngine
{
    private static readonly double[][] NoiseTables =
    [
        [1.0],                                   // Draft IQ 19–20: sempre o melhor
        [0.70, 0.20, 0.10],                      // 14–18
        [0.50, 0.25, 0.15, 0.10],                // 8–13 (DESIGN.md: IQ 10)
        [0.35, 0.22, 0.15, 0.12, 0.09, 0.07],    // até 7 (DESIGN.md: IQ 5)
    ];

    private readonly MetaContext _meta;
    private readonly DraftBalance _cfg;
    private readonly IReadOnlyList<DraftStep> _order;
    private readonly DraftTeam[] _teams;
    private readonly bool[] _unavailable;
    private readonly int[][] _picks = [[-1, -1, -1, -1, -1], [-1, -1, -1, -1, -1]];
    private readonly List<int>[] _bans = [[], []];
    private readonly List<DraftAction> _log = [];

    public int FirstPickSide { get; }
    public int StepIndex { get; private set; }
    public bool IsComplete => StepIndex >= _order.Count;
    public DraftStep CurrentStep => _order[StepIndex];
    /// <summary>Lado (0 ou 1) que age no passo atual.</summary>
    public int CurrentSide => CurrentStep.IsTeamA ? FirstPickSide : 1 - FirstPickSide;
    public IReadOnlyList<DraftAction> Log => _log;
    public DraftTeam Team(int side) => _teams[side];
    public IReadOnlyList<int> PicksOf(int side) => _picks[side];
    public bool IsAvailable(int heroIndex) => !_unavailable[heroIndex];

    public DraftEngine(MetaContext meta, DraftBalance cfg, IReadOnlyList<DraftStep> order,
        DraftTeam side0, DraftTeam side1, int firstPickSide)
    {
        _meta = meta;
        _cfg = cfg;
        _order = order;
        _teams = [side0, side1];
        _unavailable = new bool[meta.Count];
        FirstPickSide = firstPickSide;
    }

    // ---------- Avaliação (seção 6.3) ----------

    /// <summary>
    /// HP_ef = HeroPower × (0,5 + Domínio/200) × (0,8 + FamiliaridadeMeta/500) × encaixe na posição.
    /// O encaixe (1 − penalidade × (1 − fit)) não está na seção 6.3: sem ele a IA trocava carry e offlaner.
    /// </summary>
    public double EffectivePower(int side, int heroIndex, int slot)
    {
        var player = _teams[side].Lineup[slot];
        var mastery = player.MasteryOf(_meta.HeroIds[heroIndex]);
        var fit = 1 - _cfg.PositionFitPenalty * (1 - _meta.PositionFit(heroIndex, slot + 1));
        return _meta.Power[heroIndex] * (0.5 + mastery / 200) * (0.8 + _teams[side].MetaFamiliarity / 500) * fit;
    }

    public double Score(int side) => ScoreOf(side, _picks[side], _picks[1 - side]);

    private double ScoreOf(int side, int[] own, int[] enemy)
    {
        double hp = 0, pairs = 0;
        for (var s = 0; s < 5; s++)
        {
            var h = own[s];
            if (h < 0) continue;
            hp += EffectivePower(side, h, s);
            for (var t = s + 1; t < 5; t++) if (own[t] >= 0) pairs += _meta.Synergy[h, own[t]];
            foreach (var e in enemy) if (e >= 0) pairs += _meta.Counter[h, e];
        }
        return hp + _cfg.SynergyCounterScale * pairs + CompositionScore(own);
    }

    /// <summary>Bônus e penalidades de composição; as de "falta de role" crescem com o número de picks.</summary>
    public double CompositionScore(int[] slots)
    {
        var r = Composition(slots);
        var n = slots.Count(h => h >= 0);
        if (n == 0) return 0;
        var scale = n / 5.0;
        double s = 0;
        if (!r.HasInitiator) s += _cfg.NoInitiatorPenalty * scale;
        if (!r.HasDisabler) s += _cfg.NoDisablerPenalty * scale;
        if (r.NonDamageHeroes >= 3) s += _cfg.FewDamagePenalty;
        if (r.SingleDamageType) s += _cfg.SingleDamageTypePenalty * scale;
        s += _cfg.OffPositionPenalty * r.OffPosition;
        return s;
    }

    public CompositionReport Composition(int[] slots)
    {
        bool initiator = false, disabler = false, magic = false, physical = false;
        int nonDamage = 0, off = 0, n = 0;
        for (var s = 0; s < 5; s++)
        {
            var h = slots[s];
            if (h < 0) continue;
            n++;
            initiator |= _meta.Has(h, HeroRoles.Initiator);
            disabler |= _meta.Has(h, HeroRoles.Disabler);
            magic |= _meta.DealsMagic[h];
            physical |= _meta.DealsPhysical[h];
            if (!_meta.Has(h, HeroRoles.Carry) && !_meta.Has(h, HeroRoles.Nuker)) nonDamage++;
            if (!_meta.IsViable(h, s + 1)) off++;
        }
        return new CompositionReport(initiator, disabler, nonDamage, n >= 3 && magic != physical, off);
    }

    // ---------- Candidatos (seção 6.4) ----------

    public IReadOnlyList<DraftCandidate> Candidates(int side)
    {
        var step = CurrentStep;
        return step.IsPick ? PickCandidates(side, step.Phase - 1) : BanCandidates(side, step.Phase - 1);
    }

    /// <summary>As 3 melhores opções para o draft ao vivo, com o motivo de cada uma.</summary>
    public IReadOnlyList<DraftCandidate> Suggest(int side, int count = 3) => Candidates(side).Take(count).ToList();

    private double Lambda(int side) =>
        _cfg.Lambda * Math.Clamp(1.3 - _teams[side].Captain.Attributes[Domain.Players.Attribute.DraftIq] / 40, 0.6, 1.3);

    private List<DraftCandidate> PickCandidates(int side, int phase)
    {
        // A IA só põe herói em posição viável (≥ 15% de presença real). Se não houver nenhum,
        // relaxa: primeiro a viabilidade, depois o Teimoso (seção 4.3: forçado fora do pool, moral cai).
        var result = PickCandidates(side, phase, respectStubborn: true, viableOnly: true);
        if (result.Count == 0) result = PickCandidates(side, phase, respectStubborn: true, viableOnly: false);
        return result.Count > 0 ? result : PickCandidates(side, phase, respectStubborn: false, viableOnly: false);
    }

    private List<DraftCandidate> PickCandidates(int side, int phase, bool respectStubborn, bool viableOnly)
    {
        var own = _picks[side];
        var enemy = _picks[1 - side];
        var ownCount = own.Count(h => h >= 0);
        var progress = ownCount / 5.0;
        var wHp = 1.2 - 0.4 * progress;
        var wCounter = 0.6 + 0.8 * progress;
        var lambda = Lambda(side);
        var compBefore = CompositionScore(own);
        var result = new List<DraftCandidate>(_meta.Count);

        for (var h = 0; h < _meta.Count; h++)
        {
            if (_unavailable[h]) continue;
            DraftCandidate? best = null;
            for (var slot = 0; slot < 5; slot++)
            {
                if (own[slot] >= 0) continue;
                var player = _teams[side].Lineup[slot];
                if (respectStubborn && player.Has(Trait.Teimoso) && !player.InPool(_meta.HeroIds[h])) continue;
                if (viableOnly && !_meta.IsViable(h, slot + 1)) continue;

                var hp = EffectivePower(side, h, slot);
                double syn = 0, ctr = 0;
                foreach (var o in own) if (o >= 0) syn += _meta.Synergy[h, o];
                foreach (var e in enemy)
                    if (e >= 0) ctr += _meta.Counter[h, e] - _meta.Counter[e, h];
                own[slot] = h;
                var comp = CompositionScore(own) - compBefore;
                own[slot] = -1;

                var flex = progress < 0.4 && _meta.ViablePositionCount(h) >= 2 ? _cfg.FlexBonus : 0;
                // Prior ponderado pelo encaixe: "pros pegam Drow no fim do draft" vale para a pos 1, não para a pos 4.
                var prior = _meta.HasPriors
                    ? lambda * Math.Log(0.01 + _meta.PickPrior[h, phase] * _meta.PositionFit(h, slot + 1))
                    : 0;
                var score = wHp * hp + _cfg.SynergyCounterScale * (syn + wCounter * ctr) + comp + flex + prior;
                if (best is null || score > best.Score)
                    best = new DraftCandidate(h, slot, score)
                    {
                        Power = hp, Synergy = syn, Counter = ctr, Composition = comp, Prior = prior,
                    };
            }
            if (best is not null) result.Add(best);
        }

        result.Sort((a, b) => b.Score.CompareTo(a.Score));
        return result.Select(c => c with { Reason = PickReason(c, side) }).ToList();
    }

    private List<DraftCandidate> BanCandidates(int side, int phase)
    {
        var enemySide = 1 - side;
        var enemy = _teams[enemySide];
        var mine = _picks[side];
        var lambda = Lambda(side);
        var result = new List<DraftCandidate>(_meta.Count);

        for (var h = 0; h < _meta.Count; h++)
        {
            if (_unavailable[h]) continue;
            var heroId = _meta.HeroIds[h];
            // Ameaça: quanto o herói renderia nas mãos de quem ainda não tem herói no time inimigo.
            var threat = _meta.Power[h] * 0.6;
            var signature = false;
            for (var slot = 0; slot < 5; slot++)
            {
                if (_picks[enemySide][slot] >= 0) continue;
                var p = enemy.Lineup[slot];
                var viable = _meta.IsViable(h, slot + 1) ? 1.0 : 0.6;
                threat = Math.Max(threat, _meta.Power[h] * (0.5 + p.MasteryOf(heroId) / 200) * viable);
                if (p.Signature?.HeroId == heroId) signature = true;
            }
            double counterThreat = 0;
            foreach (var m in mine) if (m >= 0) counterThreat += _meta.Counter[h, m];
            var sig = signature ? _cfg.SignatureBanBonus * (_teams[side].HasScouting ? 1 : 0.5) : 0;
            var prior = _meta.HasPriors ? lambda * Math.Log(0.01 + _meta.BanPrior[h, phase]) : 0;
            var score = threat + sig + 0.5 * _cfg.SynergyCounterScale * counterThreat + prior;
            result.Add(new DraftCandidate(h, -1, score)
            {
                Power = threat, Counter = counterThreat, Prior = prior,
                Reason = signature ? $"herói assinatura de {enemy.Lineup.First(x => x.Signature?.HeroId == heroId).Nick}"
                    : counterThreat > 0.05 ? $"counter dos nossos picks: {counterThreat / 4 * 100:+0;-0}%"
                    : $"tier {_meta.Tiers[h]} no patch {_meta.Patch}",
            });
        }

        result.Sort((a, b) => b.Score.CompareTo(a.Score));
        return result;
    }

    private string PickReason(DraftCandidate c, int side)
    {
        int counterHero = -1, synHero = -1;
        double counterValue = 0, synValue = 0;
        foreach (var e in _picks[1 - side])
            if (e >= 0 && _meta.Counter[c.HeroIndex, e] > counterValue) (counterHero, counterValue) = (e, _meta.Counter[c.HeroIndex, e]);
        foreach (var o in _picks[side])
            if (o >= 0 && _meta.Synergy[c.HeroIndex, o] > synValue) (synHero, synValue) = (o, _meta.Synergy[c.HeroIndex, o]);
        var player = _teams[side].Lineup[c.Slot].Nick;
        // Log-odds perto de 50%: Δp ≈ Δlogit / 4.
        if (counterHero >= 0 && counterValue >= 0.08 && counterValue >= synValue)
            return $"counter de {_meta.Names[counterHero]}: {counterValue / 4 * 100:+0}% ({player})";
        if (synHero >= 0 && synValue >= 0.08)
            return $"sinergia com {_meta.Names[synHero]}: {synValue / 4 * 100:+0}% ({player})";
        if (c.Composition > 2) return $"fecha a composição ({player})";
        return $"tier {_meta.Tiers[c.HeroIndex]}, domínio {_teams[side].Lineup[c.Slot].MasteryOf(_meta.HeroIds[c.HeroIndex]):0} ({player})";
    }

    // ---------- Decisão ----------

    /// <summary>O capitão (IA) decide o passo atual, com ruído pelo Draft IQ e respeitando diretrizes no top 5.</summary>
    public DraftAction AiAct(IRandomSource rng)
    {
        var side = CurrentSide;
        var team = _teams[side];
        var candidates = Candidates(side);
        var chosen = Choose(rng, side, candidates);

        var guided = FollowGuidelines(team.Guidelines, candidates);
        if (guided is not null) chosen = guided;
        return Apply(chosen.HeroIndex, chosen.Slot, byHuman: false);
    }

    private DraftCandidate Choose(IRandomSource rng, int side, IReadOnlyList<DraftCandidate> candidates)
    {
        var iq = _teams[side].Captain.Attributes[Domain.Players.Attribute.DraftIq];
        var table = iq >= 19 ? NoiseTables[0] : iq >= 14 ? NoiseTables[1] : iq >= 8 ? NoiseTables[2] : NoiseTables[3];
        var n = Math.Min(table.Length, candidates.Count);
        var total = table.Take(n).Sum();
        var u = rng.NextDouble() * total;
        for (var i = 0; i < n; i++)
        {
            u -= table[i];
            if (u <= 0) return candidates[i];
        }
        return candidates[0];
    }

    /// <summary>Seção 6.4, item 4: segue a diretriz se o candidato estiver no top N; fora disso, ignora.</summary>
    private DraftCandidate? FollowGuidelines(DraftGuidelines g, IReadOnlyList<DraftCandidate> candidates)
    {
        if (g.Level == DraftInterference.Livre) return null;
        var top = candidates.Take(_cfg.GuidelineTopN).ToList();
        if (!CurrentStep.IsPick)
        {
            foreach (var heroId in g.PriorityBans)
            {
                var c = top.Find(x => _meta.HeroIds[x.HeroIndex] == heroId);
                if (c is not null) return c;
            }
            return null;
        }
        if (g.Style == DraftStyle.Nenhum) return null;
        return top.Where(c => MatchesStyle(c.HeroIndex, g.Style))
            .OrderByDescending(c => c.Score + _cfg.StyleBonus)
            .FirstOrDefault();
    }

    public bool MatchesStyle(int h, DraftStyle style) => style switch
    {
        DraftStyle.Luta => _meta.Has(h, HeroRoles.Initiator) || _meta.Has(h, HeroRoles.Durable),
        DraftStyle.Push => _meta.Has(h, HeroRoles.Pusher),
        DraftStyle.LateGame => _meta.Curve[h, 2] >= 1.05,
        DraftStyle.PickOff => _meta.Has(h, HeroRoles.Disabler) && (_meta.Has(h, HeroRoles.Nuker) || _meta.Has(h, HeroRoles.Escape)),
        _ => false,
    };

    /// <summary>Aplica uma ação no passo atual. Para ban, <paramref name="slot"/> é ignorado.</summary>
    public DraftAction Apply(int heroIndex, int slot, bool byHuman = true)
    {
        if (IsComplete) throw new InvalidOperationException("Draft já terminou");
        if (_unavailable[heroIndex]) throw new InvalidOperationException($"{_meta.Names[heroIndex]} já foi escolhido ou banido");
        var side = CurrentSide;
        var step = CurrentStep;
        if (step.IsPick)
        {
            if (slot is < 0 or > 4 || _picks[side][slot] >= 0) throw new InvalidOperationException($"Posição {slot + 1} inválida ou ocupada");
            _picks[side][slot] = heroIndex;
        }
        else
        {
            _bans[side].Add(heroIndex);
            slot = -1;
        }
        _unavailable[heroIndex] = true;
        var action = new DraftAction(StepIndex, side, step.IsPick, heroIndex, slot, byHuman);
        _log.Add(action);
        StepIndex++;
        return action;
    }

    /// <summary>Roda os passos restantes com a IA dos dois lados.</summary>
    public DraftResult RunToEnd(IRandomSource rng)
    {
        while (!IsComplete) AiAct(rng);
        return Result();
    }

    public DraftResult Result() => new()
    {
        Picks = [[.. _picks[0]], [.. _picks[1]]],
        Bans = [_bans[0].ToList(), _bans[1].ToList()],
        Score = [Score(0), Score(1)],
        Composition = [Composition(_picks[0]), Composition(_picks[1])],
        Log = _log.ToList(),
        FirstPickSide = FirstPickSide,
    };

    /// <summary>Monta um resultado com heróis já definidos (backtest e cenários do SimRunner).</summary>
    public DraftResult Fixed(int[] picks0, int[] picks1)
    {
        for (var s = 0; s < 5; s++)
        {
            _picks[0][s] = picks0[s];
            _picks[1][s] = picks1[s];
        }
        return Result();
    }
}
