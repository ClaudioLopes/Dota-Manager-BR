using DotaManager.Domain.Career;
using DotaManager.Domain.Players;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Meta;
using DotaManager.Simulation.Random;
using Attribute = DotaManager.Domain.Players.Attribute;

namespace DotaManager.Simulation.Match;

/// <summary>
/// Motor de partida (DESIGN.md seÃ§Ã£o 7): 3 fases, eventos resolvidos por disputa logÃ­stica, determinÃ­stico dado o seed.
/// Lado 0 = Radiant, lado 1 = Dire.
/// </summary>
public static class MatchEngine
{
    public static MatchResult Simulate(MatchSetup setup, MetaContext meta, MatchBalance cfg) =>
        new Simulation(setup, meta, cfg).Run();

    private enum ContestKind { Lane, Gank, Rune, Teamfight, PickOff, Push, Roshan, Siege }

    /// <summary>Contrafactuais para o fator decisivo (seÃ§Ã£o 7.7).</summary>
    private readonly record struct Toggles(bool NoHero, bool EqualSkill, bool NoFatigue, bool NoComposure, bool NoNoise)
    {
        public static readonly Toggles None = default;
    }

    private sealed class Simulation
    {
        private const int Top = 0, MidLane = 1, Bot = 2;
        private static readonly string[] LaneName = ["top", "meio", "bot"];
        private static readonly string[] TierName = ["T1", "T2", "T3"];

        private static readonly Attribute[] LaneCore = [Attribute.Laning, Attribute.LastHit];
        private static readonly Attribute[] LaneSupport = [Attribute.Laning, Attribute.MapReading];
        private static readonly Attribute[] Roamer = [Attribute.MapReading, Attribute.Mechanics];
        private static readonly Attribute[] GankTarget = [Attribute.Reaction, Attribute.MapReading];
        private static readonly Attribute[] RuneSet = [Attribute.Mechanics, Attribute.MapReading];
        private static readonly Attribute[] MidFight = [Attribute.Mechanics, Attribute.Positioning, Attribute.Communication, Attribute.DecisionMaking];
        private static readonly Attribute[] LateFight = [Attribute.DecisionMaking, Attribute.Composure, Attribute.Positioning, Attribute.Mechanics];
        private static readonly Attribute[] Hunter = [Attribute.MapReading, Attribute.Mechanics, Attribute.DecisionMaking];
        private static readonly Attribute[] Prey = [Attribute.Reaction, Attribute.Positioning, Attribute.MapReading];
        private static readonly Attribute[] PushSet = [Attribute.DecisionMaking, Attribute.Communication];
        private static readonly Attribute[] RoshanSet = [Attribute.DecisionMaking, Attribute.Mechanics, Attribute.Communication];

        private readonly MatchSetup _setup;
        private readonly MetaContext _meta;
        private readonly MatchBalance _cfg;
        private readonly IRandomSource _rng;
        private readonly Narrator? _narrator;
        private readonly MatchTeam[] _teams;
        private readonly FactorTracker _factors = new();

        // Jogadores: Ã­ndice = lado Ã— 5 + slot.
        private readonly Player[] _players = new Player[10];
        private readonly int[] _hero = new int[10];
        private readonly double[] _heroPower = new double[10];
        private readonly double[] _fatigueMult = new double[10];
        private readonly double[] _formMult = new double[10];
        private readonly double[] _noiseSd = new double[10];
        private readonly double[] _signature = new double[10];
        private readonly double[] _ego = new double[10];
        private readonly double[] _earned = new double[10];
        private readonly int[] _kills = new int[10];
        private readonly int[] _deaths = new int[10];
        private readonly double[] _buybackReady = new double[10];
        private readonly double[] _eps = new double[10];

        private readonly int[,] _towersDown = new int[2, 3];
        private readonly bool[,] _raxDown = new bool[2, 3];
        private readonly List<(double T, double Delta)> _goldTimeline = [];
        private readonly List<MatchEvent> _events = [];
        private readonly int[] _lanesLost = new int[2];
        private readonly int[] _teamKills = new int[2];
        private readonly List<(double T, int Side)> _killLog = [];

        private double _t;
        private double _nwDiff; // Radiant âˆ’ Dire
        private double _momentum; // + favorece o Radiant
        private bool _roshanAlive = true;
        private double _roshanBackAt;
        private int _aegisSide = -1;
        private double _aegisUntil;
        private double? _firstRoshan;
        private bool _firstBlood;
        private int _winner = -1;

        public Simulation(MatchSetup setup, MetaContext meta, MatchBalance cfg)
        {
            _setup = setup;
            _meta = meta;
            _cfg = cfg;
            _rng = new SeededRandom(setup.Seed);
            _narrator = setup.Narrate ? new Narrator(new SeededRandom(setup.Seed ^ 0x5bd1e995)) : null;
            _teams = [setup.Radiant, setup.Dire];

            for (var side = 0; side < 2; side++)
            for (var slot = 0; slot < 5; slot++)
            {
                var i = side * 5 + slot;
                var p = _teams[side].Lineup[slot];
                var h = setup.Draft.Picks[side][slot];
                _players[i] = p;
                _hero[i] = h;
                var heroId = meta.HeroIds[h];
                var fit = 1 - cfg.PositionFitPenalty * (1 - meta.PositionFit(h, slot + 1));
                _heroPower[i] = meta.Power[h] * (0.5 + p.MasteryOf(heroId) / 200) * (0.8 + _teams[side].MetaFamiliarity / 500) * fit;
                _fatigueMult[i] = 1 - Math.Max(0, p.Fatigue - cfg.FatigueThreshold) / 10 * cfg.FatiguePer10;
                _formMult[i] = 1 + cfg.FormCoef * p.Form;
                _noiseSd[i] = (21 - p.Attributes[Attribute.Consistency]) * cfg.ConsistencyNoise;
                var isSignature = p.Signature?.HeroId == heroId;
                _signature[i] = isSignature ? Player.SignatureBonus : 0;
                _ego[i] = isSignature && p.Has(Trait.EgoAlto) ? cfg.EgoMechanicsBonus : 0;
            }
        }

        public MatchResult Run()
        {
            Laning();
            _t = _cfg.LaningEndMinute;
            while (_winner < 0)
            {
                _t += _cfg.EventIntervalMin + (_cfg.EventIntervalMax - _cfg.EventIntervalMin) * _rng.NextDouble();
                if (_t >= _cfg.HardCapMinute)
                {
                    _t = _cfg.HardCapMinute;
                    EndGame(_nwDiff >= 0 ? 0 : 1);
                    break;
                }
                if (_aegisSide >= 0 && _t > _aegisUntil) _aegisSide = -1;
                if (!_roshanAlive && _t >= _roshanBackAt) _roshanAlive = true;
                _momentum *= _cfg.MomentumDecay;
                NextEvent();
            }
            return BuildResult();
        }

        // ================= Laning (0â€“12 min) =================

        private bool _inLaning;
        private readonly List<(double T, int Killer, int Victim, MatchEventKind Kind, int Lane)> _laningKills = [];

        private void Laning()
        {
            // As kills da fase de lanes são narradas no fim, em ordem de tempo, para o first blood ser o primeiro.
            _inLaning = true;
            LaningEvents();
            _inLaning = false;
            foreach (var (t, killer, victim, kind, lane) in _laningKills.OrderBy(k => k.T))
            {
                var side = killer / 5;
                if (!_firstBlood)
                {
                    _firstBlood = true;
                    Narrate(t, MatchEventKind.FirstBlood, side, Vars(killer, victim, lane));
                }
                else Narrate(t, kind, side, Vars(killer, victim, lane));
            }
        }

        private void LaningEvents()
        {
            // Radiant: safe = bot (1+5), off = top (3+4). Dire: safe = top (1+5), off = bot (3+4).
            LaneDuel(Bot, [0, 4], [7, 8]);
            LaneDuel(MidLane, [1], [6]);
            LaneDuel(Top, [2, 3], [5, 9]);
            Rune();
            for (var side = 0; side < 2; side++)
            {
                var roamer = side * 5 + 3;
                var mr = _players[roamer].Attributes[Attribute.MapReading];
                var attempts = 1 + (_rng.NextDouble() < mr / 25 ? 1 : 0) + (_rng.NextDouble() < mr / 40 ? 1 : 0);
                for (var g = 0; g < attempts; g++) Gank(side, roamer);
            }
        }

        private void LaneDuel(int lane, int[] radiant, int[] dire)
        {
            // Matchup de lane: counters entre os heróis que se enfrentam (média dos dois sentidos).
            double matchup = 0;
            foreach (var r in radiant)
            foreach (var d in dire)
                matchup += (_meta.Counter[_hero[r], _hero[d]] - _meta.Counter[_hero[d], _hero[r]]) / 2;
            var p = Contest(radiant, dire, radiant.Select(SetForLane).ToArray(), dire.Select(SetForLane).ToArray(),
                _cfg.LaneCounterWeight * matchup, fight: false, phase: 0, _cfg.FactorWeights.LaneDuel, ContestKind.Lane);
            var margin = Math.Clamp(p - 0.5 + _rng.NextGaussian(0, _cfg.LaneNoise), -0.5, 0.5);
            var winnerSide = margin >= 0 ? 0 : 1;
            var winners = winnerSide == 0 ? radiant : dire;
            var losers = winnerSide == 0 ? dire : radiant;
            var gold = Math.Abs(margin) * 2 * _cfg.LaneMaxGold;

            // O ouro da lane entra ao longo da fase: 10/12 atÃ© o minuto 10.
            AddGold(9.9, winnerSide, gold * 10 / 12, winners);
            AddGold(_cfg.LaningEndMinute, winnerSide, gold * 2 / 12, winners);

            var lambda = _cfg.LaneKillsBase + Math.Abs(margin) * _cfg.LaneKillsPerMargin;
            var kills = Poisson(lambda);
            var killEvents = new List<(double T, int Killer, int Victim)>();
            for (var k = 0; k < kills; k++)
            {
                var winnerKills = _rng.NextDouble() < Math.Min(0.9, 0.5 + Math.Abs(margin));
                var killers = winnerKills ? winners : losers;
                var victims = winnerKills ? losers : winners;
                killEvents.Add((2 + 10 * _rng.NextDouble(), killers[_rng.Next(0, killers.Length)], PickVictim(victims)));
            }
            foreach (var (t, killer, victim) in killEvents.OrderBy(e => e.T))
                Kill(t, killer, victim, MatchEventKind.LaneKill, lane);

            if (gold >= 300) _lanesLost[1 - winnerSide]++;
            if (Math.Abs(margin) > _cfg.LaneLossMargin && _rng.NextDouble() < _cfg.LaneLossT1Chance)
                DestroyTower(11 + _rng.NextDouble(), winnerSide, lane, MatchEventKind.Tower);

            if (_narrator is not null && gold >= 300)
                Narrate(_cfg.LaningEndMinute, MatchEventKind.LaneResult, winnerSide, new() { ["lane"] = LaneName[lane], ["gold"] = $"{gold:0}" });
        }

        private Attribute[] SetForLane(int i) => i % 5 <= 2 ? LaneCore : LaneSupport;

        private void Rune()
        {
            var p = Contest([1], [6], [RuneSet], [RuneSet], 0, false, 0, 0, ContestKind.Rune);
            var winner = _rng.NextDouble() < p ? 1 : 6;
            AddGold(6, winner / 5, _cfg.RuneGold, [winner]);
            if (_rng.NextDouble() < 0.4) Narrate(6, MatchEventKind.Rune, winner / 5, Vars(winner));
        }

        private void Gank(int side, int roamer)
        {
            var enemy = 1 - side;
            var target = enemy * 5 + _rng.Next(0, 3);
            // Quem enfrenta o alvo na lane ajuda no gank.
            var partner = LaneOpponent(target);
            int[] attackers = partner == roamer ? [roamer] : [roamer, partner];
            var t = 3 + 8 * _rng.NextDouble();
            var p = Contest(attackers, [target], attackers.Select(_ => Roamer).ToArray(), [GankTarget],
                _cfg.GankBaseLogit, false, 0, _cfg.FactorWeights.Gank, ContestKind.Gank);
            if (_rng.NextDouble() < p)
                Kill(t, roamer, target, MatchEventKind.Gank, LaneOf(target));
            else
            {
                if (_rng.NextDouble() < _cfg.GankFailDeathChance) Kill(t, target, roamer, MatchEventKind.LaneKill, LaneOf(target));
                else Narrate(t, MatchEventKind.GankFail, side, Vars(roamer, target, LaneOf(target)));
            }
        }

        private static int LaneOf(int i) => (i / 5, i % 5) switch
        {
            (_, 1) => MidLane,
            (0, 0) or (0, 4) => Bot,
            (0, _) => Top,
            (1, 0) or (1, 4) => Top,
            _ => Bot,
        };

        private static int LaneOpponent(int i) => (i / 5, i % 5) switch
        {
            (0, 0) => 7, (0, 1) => 6, (0, 2) => 5, (0, 3) => 9, (0, 4) => 8,
            (1, 0) => 2, (1, 1) => 1, (1, 2) => 0, (1, 3) => 4, _ => 3,
        };

        // ================= Mid e late game =================

        private void NextEvent()
        {
            var phase = _t < _cfg.LateGameMinute ? 1 : 2;
            var leader = _nwDiff >= 0 ? 0 : 1;
            var lead = Math.Abs(_nwDiff);
            var w = _cfg.Events;
            var options = new List<(double Weight, Action Act)>();

            StanceMult[] st = [Stance(0), Stance(1)];
            var tf = w.Teamfight * (_teams[0].Style.Teamfight + _teams[1].Style.Teamfight) / 2 * (phase == 2 ? 1.3 : 1)
                     * (st[0].Teamfight + st[1].Teamfight) / 2;
            options.Add((tf, () => Teamfight(phase)));

            for (var s = 0; s < 2; s++)
            {
                var side = s;
                var style = _teams[s].Style;
                var ahead = s == leader;
                var m = st[s];
                options.Add((w.PickOff * style.PickOff * m.PickOff, () => PickOff(side, phase, smoke: false)));
                options.Add((w.SmokeGank * style.PickOff * (phase == 1 ? 1.2 : 0.8) * m.PickOff, () => PickOff(side, phase, smoke: true)));

                if (HasTowerToHit(side))
                    options.Add((w.Push * style.Push * (ahead ? 1 + lead / 5000 : 0.5) * m.Push, () => Push(side, phase)));

                if (_roshanAlive && _t >= _cfg.RoshanFirstMinute)
                    options.Add((w.Roshan * style.Roshan * (ahead ? 1.5 : 0.7) * m.Roshan, () => Roshan(side, phase)));

                // Farm seguro: quem está atrás no ouro, ou quem o manager mandou farmar (Farmar) mesmo sem estar atrás.
                if ((!ahead && lead > 2000) || m.Farm > 1)
                {
                    var late = LateCurve(side);
                    options.Add((w.SafeFarm * style.Farm * late * _cfg.SafeFarmWeight * m.Farm, () => SafeFarm(side, late)));
                }

                if (HighGroundOpen(side))
                {
                    var chance = EstimateSiege(side);
                    var reckless = _teams[side].Captain.Attributes[Attribute.DecisionMaking] < _cfg.ThrowDecisionThreshold;
                    // Jogo muito longo: os dois times aceitam high ground com chance menor (megas, buybacks gastos).
                    // Antes do minuto mínimo, só com vantagem clara: high ground cedo é raro no cenário pro.
                    var minChance = (_t >= _cfg.LateSiegeMinute ? _cfg.LateHighGroundMinChance
                        : _t < _cfg.EarlySiegeMinute ? _cfg.EarlyHighGroundMinChance
                        : _cfg.HighGroundMinChance) + m.SiegeMinChanceDelta;
                    if (chance >= minChance || reckless)
                    {
                        var weight = w.Siege * (_aegisSide == side ? 2 : 1) * (phase == 2 ? 1.5 : 1) * (chance < minChance ? 0.5 : 1) * m.Siege;
                        var isThrow = chance < minChance;
                        options.Add((weight, () => Siege(side, 0, isThrow)));
                    }
                }
            }

            var total = options.Sum(o => o.Weight);
            var u = _rng.NextDouble() * total;
            foreach (var (weight, act) in options)
            {
                u -= weight;
                if (u <= 0) { act(); return; }
            }
            options[^1].Act();
        }

        private readonly record struct StanceMult(double Teamfight, double PickOff, double Push, double Roshan, double Farm,
            double Siege, double SiegeMinChanceDelta)
        {
            public static readonly StanceMult Neutral = new(1, 1, 1, 1, 1, 1, 0);
        }

        /// <summary>Postura do lado agora: a última chamada feita antes deste minuto (sem chamada, equilibrado).</summary>
        private StanceMult Stance(int side)
        {
            if (_setup.Orders.Count == 0) return StanceMult.Neutral;
            var stance = MatchStance.Equilibrado;
            foreach (var o in _setup.Orders)
                if (o.Side == side && o.FromMinute < _t) stance = o.Stance;
            var c = _cfg.Stances;
            return stance switch
            {
                MatchStance.Lutar => new(c.FightTeamfight, c.FightPickOff, c.FightPush, 1, c.FightFarm, 1, 0),
                MatchStance.Objetivos => new(c.ObjectiveTeamfight, c.ObjectivePickOff, c.ObjectivePush, c.ObjectiveRoshan, 1, c.ObjectiveSiege, c.ObjectiveSiegeMinChanceDelta),
                MatchStance.Farmar => new(c.FarmTeamfight, c.FarmPickOff, c.FarmPush, c.FarmRoshan, c.FarmFarm, c.FarmSiege, 0),
                _ => StanceMult.Neutral,
            };
        }

        private double LateCurve(int side)
        {
            double sum = 0;
            for (var s = 0; s < 5; s++) sum += _meta.Curve[_hero[side * 5 + s], 2];
            return sum / 5;
        }

        private void Teamfight(int phase)
        {
            var set = phase == 2 ? LateFight : MidFight;
            var p = Contest(Side(0), Side(1), Repeat(set), Repeat(set), 0, true, phase, _cfg.FactorWeights.Teamfight, ContestKind.Teamfight);
            var winner = _rng.NextDouble() < p ? 0 : 1;
            var pw = winner == 0 ? p : 1 - p;
            var (kw, kl) = FightKills(pw);
            var hero = ResolveFight(winner, kw, kl);
            Narrate(_t, MatchEventKind.Teamfight, winner, Merge(Vars(hero), new() { ["n"] = $"{kw}", ["m"] = $"{kl}" }));

            if (kw >= 3)
            {
                _momentum += (winner == 0 ? 1 : -1) * _cfg.MomentumPerBigFight;
                _momentum = Math.Clamp(_momentum, -1, 1);
            }
            // Luta vencida vira objetivo (seção 7.5): torre ou Roshan; vitória grande rende dois.
            var objectives = kw >= 4 ? 2 : kw >= _cfg.FightKillsForObjective ? 1 : 0;
            for (var o = 0; o < objectives && _winner < 0; o++)
            {
                // Mesmo minuto da luta: a ordenação estável mantém o objetivo antes de um cerco encadeado.
                if (_roshanAlive && _t >= _cfg.RoshanFirstMinute && _rng.NextDouble() < 0.3)
                    TakeRoshan(winner, _t);
                else if (HasTowerToHit(winner))
                    DestroyTower(_t, winner, NextTowerLane(1 - winner), MatchEventKind.Tower);
            }
            if (kw >= 4 && HighGroundOpen(winner) && _winner < 0)
                Siege(winner, 1.0, isThrow: false);
        }

        private (int Winner, int Loser) FightKills(double pWinner)
        {
            var q = Math.Clamp(_cfg.FightWinnerKillsBase + _cfg.FightWinnerKillsSlope * (pWinner - 0.5), 0.05, 0.95);
            var ql = Math.Clamp(_cfg.FightLoserKillsQ * (1.5 - pWinner), 0.02, 0.9);
            return (1 + Binomial(4, q), Binomial(2, ql));
        }

        /// <summary>Distribui as mortes da luta (vÃ­timas com peso inverso ao Posicionamento). Retorna o destaque.</summary>
        private int ResolveFight(int winner, int killsByWinner, int killsByLoser)
        {
            var loser = 1 - winner;
            var deadLosers = PickVictims(loser, killsByWinner);
            var deadWinners = PickVictims(winner, killsByLoser);
            var star = winner * 5 + _rng.Next(0, 5);
            foreach (var v in deadLosers) Kill(_t, WeightedKiller(winner), v, null, -1);
            foreach (var v in deadWinners) Kill(_t, WeightedKiller(loser), v, null, -1);
            // Destaque: quem mais matou do vencedor nesta partida.
            for (var s = 0; s < 5; s++) if (_kills[winner * 5 + s] > _kills[star]) star = winner * 5 + s;
            return star;
        }

        private int WeightedKiller(int side)
        {
            // Cores matam mais: pesos 3, 2.5, 2, 1, 0.8.
            double[] w = [3, 2.5, 2, 1, 0.8];
            var u = _rng.NextDouble() * w.Sum();
            for (var s = 0; s < 5; s++) { u -= w[s]; if (u <= 0) return side * 5 + s; }
            return side * 5;
        }

        private void PickOff(int side, int phase, bool smoke)
        {
            var enemy = 1 - side;
            var target = enemy * 5 + PickWeighted(5, s => 21 - _players[enemy * 5 + s].Attributes[Attribute.MapReading]);
            int[] hunters = [side * 5 + 2, side * 5 + 3, side * 5 + (smoke ? 1 : 4)];
            var baseLogit = _cfg.PickOffBaseLogit + (smoke ? 0.2 : 0);
            var p = Contest(hunters, [target], Repeat(Hunter, 3), [Prey], baseLogit, false, phase, _cfg.FactorWeights.PickOff, ContestKind.PickOff);
            if (_rng.NextDouble() < p)
            {
                var hunter = hunters[_rng.Next(0, 3)];
                var kills = 1;
                Kill(_t, hunter, target, null, -1);
                if (_rng.NextDouble() < (smoke ? 0.5 : 0.25))
                {
                    var second = enemy * 5 + _rng.Next(0, 5);
                    if (second != target) { Kill(_t, hunters[_rng.Next(0, 3)], second, null, -1); kills++; }
                }
                Narrate(_t, smoke ? MatchEventKind.Smoke : MatchEventKind.PickOff, side, Merge(Vars(hunter, target), new() { ["n"] = $"{kills}" }));
                if (smoke && _rng.NextDouble() < 0.4 && HasTowerToHit(side))
                    DestroyTower(_t + 0.5, side, NextTowerLane(enemy), MatchEventKind.Tower);
            }
            else
            {
                var died = _rng.NextDouble() < 0.5 ? hunters[_rng.Next(0, 3)] : -1;
                if (died >= 0) Kill(_t, target, died, null, -1);
                Narrate(_t, smoke ? MatchEventKind.SmokeFail : MatchEventKind.PickOffFail, side, Vars(died >= 0 ? died : hunters[0], target));
            }
        }

        private void Push(int side, int phase)
        {
            var enemy = 1 - side;
            var lane = NextTowerLane(enemy);
            var pushers = 0;
            for (var s = 0; s < 5; s++) if (_meta.Has(_hero[side * 5 + s], HeroRoles.Pusher)) pushers++;
            var p = Contest(Side(side), Side(enemy), Repeat(PushSet), Repeat(PushSet), _cfg.PushBaseLogit + 0.15 * pushers,
                false, phase, _cfg.FactorWeights.Push, ContestKind.Push);
            if (_rng.NextDouble() < p)
            {
                var tier = _towersDown[enemy, lane];
                DestroyTower(_t, side, lane, null);
                Narrate(_t, MatchEventKind.Push, side, new() { ["lane"] = LaneName[lane], ["tier"] = TierName[tier] });
                // Com vantagem grande o push emenda na torre seguinte.
                var lead = side == 0 ? _nwDiff : -_nwDiff;
                if (lead >= _cfg.DoublePushLead && HasTowerToHit(side))
                    DestroyTower(_t + 0.7, side, NextTowerLane(enemy), MatchEventKind.Tower);
            }
            else
            {
                var deaths = Binomial(2, 0.4);
                foreach (var v in PickVictims(side, deaths)) Kill(_t, WeightedKiller(enemy), v, null, -1);
                Narrate(_t, MatchEventKind.PushFail, side, new() { ["lane"] = LaneName[lane], ["tier"] = TierName[_towersDown[enemy, lane]], ["n"] = $"{deaths}" });
            }
        }

        private void Roshan(int side, int phase)
        {
            var enemy = 1 - side;
            if (_rng.NextDouble() < _cfg.RoshanContestChance)
            {
                var p = Contest(Side(side), Side(enemy), Repeat(RoshanSet), Repeat(RoshanSet), 0, true, phase, _cfg.FactorWeights.Roshan, ContestKind.Roshan);
                var winner = _rng.NextDouble() < p ? side : enemy;
                var pw = winner == side ? p : 1 - p;
                var (kw, kl) = FightKills(pw);
                var star = ResolveFight(winner, kw, kl);
                Narrate(_t, MatchEventKind.Teamfight, winner, Merge(Vars(star), new() { ["n"] = $"{kw}", ["m"] = $"{kl}" }));
                TakeRoshan(winner, _t + 0.5);
            }
            else TakeRoshan(side, _t);
        }

        private void TakeRoshan(int side, double t)
        {
            _roshanAlive = false;
            _roshanBackAt = t + _cfg.RoshanRespawnMin + (_cfg.RoshanRespawnMax - _cfg.RoshanRespawnMin) * _rng.NextDouble();
            _aegisSide = side;
            _aegisUntil = t + _cfg.AegisMinutes;
            _firstRoshan ??= t;
            AddGold(t, side, _cfg.RoshanGold, Side(side));
            Narrate(t, MatchEventKind.Roshan, side, Vars(side * 5));
        }

        private void SafeFarm(int side, double lateCurve)
        {
            var recovered = Math.Abs(_nwDiff) * _cfg.SafeFarmRecovery * lateCurve;
            AddGold(_t, side, recovered, Side(side));
            Narrate(_t, MatchEventKind.SafeFarm, side, new());
        }

        private double EstimateSiege(int side)
        {
            var p = Contest(Side(side), Side(1 - side), Repeat(LateFight), Repeat(LateFight), -_cfg.HighGroundDefenseLogit,
                true, 2, 0, ContestKind.Siege, estimateOnly: true);
            return p;
        }

        /// <summary>Tentativa de high ground. Precisa derrubar barracks antes do Ancient (seÃ§Ã£o 7.5).</summary>
        private void Siege(int side, double extraLogit, bool isThrow)
        {
            var enemy = 1 - side;
            if (isThrow) Narrate(_t, MatchEventKind.Throw, side, new());
            var raxBefore = RaxDown(enemy);
            var lane = SiegeLane(enemy);
            var p = Contest(Side(side), Side(enemy), Repeat(LateFight), Repeat(LateFight), -_cfg.HighGroundDefenseLogit + extraLogit,
                true, 2, _cfg.FactorWeights.Siege, ContestKind.Siege);
            if (_rng.NextDouble() < p)
            {
                var (kw, kl) = FightKills(p);
                var dead = PickVictims(enemy, kw);
                foreach (var v in dead) Kill(_t, WeightedKiller(side), v, null, -1);
                foreach (var v in PickVictims(side, kl)) Kill(_t, WeightedKiller(enemy), v, null, -1);
                if (lane >= 0)
                {
                    _raxDown[enemy, lane] = true;
                    AddGold(_t, side, _cfg.BarracksGold, Side(side));
                    Narrate(_t, MatchEventKind.Barracks, side, new() { ["lane"] = LaneName[lane] });
                }
                if (raxBefore >= 1 || kw >= _cfg.AncientKillsNeeded)
                {
                    // Defesa do Ancient: quem morreu e tem buyback pode voltar.
                    var buybacks = dead.Where(v => _buybackReady[v] <= _t).ToList();
                    if (buybacks.Count >= 2 && _rng.NextDouble() < 0.7)
                    {
                        foreach (var v in buybacks) _buybackReady[v] = _t + _cfg.BuybackCooldownMinutes;
                        Narrate(_t, MatchEventKind.Buyback, enemy, Vars(buybacks[0]));
                    }
                    else EndGame(side);
                }
            }
            else
            {
                var deaths = 2 + Binomial(2, 0.5);
                foreach (var v in PickVictims(side, deaths)) Kill(_t, WeightedKiller(enemy), v, null, -1);
                _momentum = Math.Clamp(_momentum + (enemy == 0 ? 1 : -1) * _cfg.MomentumPerBigFight, -1, 1);
                if (_aegisSide == side) _aegisSide = -1;
                Narrate(_t, MatchEventKind.SiegeFail, side, new() { ["n"] = $"{deaths}" });
            }
        }

        private void EndGame(int winner)
        {
            _winner = winner;
            Narrate(_t, MatchEventKind.Ancient, winner, new());
        }

        // ================= Disputa (7.3 e 7.4) =================

        private double Contest(int[] a, int[] b, Attribute[][] setA, Attribute[][] setB, double baseLogit, bool fight,
            int phase, double weight, ContestKind kind, bool estimateOnly = false)
        {
            foreach (var i in a) _eps[i] = estimateOnly ? 0 : _rng.NextGaussian(0, _noiseSd[i]);
            foreach (var i in b) _eps[i] = estimateOnly ? 0 : _rng.NextGaussian(0, _noiseSd[i]);

            var p = Probability(a, b, setA, setB, baseLogit, fight, phase, Toggles.None);
            if (estimateOnly) return p;

            var sideA = a[0] / 5;
            var pRadiant = sideA == 0 ? p : 1 - p;
            if (kind == ContestKind.Lane)
            {
                _factors.AddLane(weight, pRadiant);
                return p;
            }

            Span<double> cf = stackalloc double[FactorTracker.Counterfactuals.Length];
            cf[0] = Probability(a, b, setA, setB, baseLogit, fight, phase, Toggles.None with { NoHero = true });
            cf[1] = Probability(a, b, setA, setB, baseLogit, fight, phase, Toggles.None with { EqualSkill = true });
            cf[2] = Probability(a, b, setA, setB, baseLogit, fight, phase, Toggles.None with { NoFatigue = true });
            cf[3] = Probability(a, b, setA, setB, baseLogit, fight, phase, Toggles.None with { NoComposure = true });
            cf[4] = Probability(a, b, setA, setB, baseLogit, fight, phase, Toggles.None with { NoNoise = true });
            if (sideA == 1) for (var i = 0; i < cf.Length; i++) cf[i] = 1 - cf[i];
            _factors.AddContest(weight, pRadiant, cf);
            return p;
        }

        private double Probability(int[] a, int[] b, Attribute[][] setA, Attribute[][] setB, double baseLogit, bool fight,
            int phase, Toggles tg)
        {
            var sideA = a[0] / 5;
            var sideB = 1 - sideA;
            double pooled = 0;
            if (tg.EqualSkill)
            {
                for (var j = 0; j < a.Length; j++) pooled += Atr(a[j], setA[j], tg);
                for (var j = 0; j < b.Length; j++) pooled += Atr(b[j], setB[j], tg);
                pooled /= a.Length + b.Length;
            }

            var sa = Strength(a, setA, phase, tg, pooled) * TeamMult(sideA);
            var sb = Strength(b, setB, phase, tg, pooled) * TeamMult(sideB);
            var draftBonus = fight && !tg.NoHero
                ? (_setup.Draft.Score[sideA] - _setup.Draft.Score[sideB]) * _cfg.DraftBonusCoef
                : 0;
            var nwA = (sideA == 0 ? _nwDiff : -_nwDiff) / 1000;
            var logit = baseLogit + (sa - sb + draftBonus) / _cfg.K
                        + Math.Clamp(nwA * _cfg.NetWorthLogitPer1000, -_cfg.NetWorthLogitCap, _cfg.NetWorthLogitCap)
                        + _momentum * _cfg.MomentumLogit * (sideA == 0 ? 1 : -1);
            if (fight && _aegisSide >= 0) logit += _aegisSide == sideA ? _cfg.AegisLogit : -_cfg.AegisLogit;
            // Vantagem estrutural da ordem do draft (seção 11.2), medida no winrate real do first pick.
            if (fight && !tg.NoHero) logit += _setup.Draft.FirstPickSide == sideA ? _cfg.FirstPickLogit : -_cfg.FirstPickLogit;
            return 1 / (1 + Math.Exp(-logit));
        }

        /// <summary>MÃ©dia do R dos envolvidos Ã— 5, para que o k valha igual em 1v1 e 5v5.</summary>
        private double Strength(int[] players, Attribute[][] sets, int phase, Toggles tg, double pooled)
        {
            double sum = 0;
            for (var j = 0; j < players.Length; j++)
            {
                var i = players[j];
                var atr = tg.EqualSkill ? pooled : Atr(i, sets[j], tg);
                // Seção 7.3: HP_ef/50 × curva. HeroPowerWeight < 1 encolhe o efeito em direção a 1 (calibração).
                var hero = tg.NoHero ? 1 : 1 + _cfg.HeroPowerWeight * (_heroPower[i] / 50 * _meta.Curve[_hero[i], phase] - 1);
                var fatigue = tg.NoFatigue ? 1 : _fatigueMult[i];
                var eps = tg.NoNoise ? 0 : _eps[i];
                sum += atr * hero * fatigue * _formMult[i] + eps;
            }
            return sum / players.Length * 5;
        }

        /// <summary>Teamplay e vantagem de patrimÃ´nio (com teto).</summary>
        private double TeamMult(int side)
        {
            var nw = (side == 0 ? _nwDiff : -_nwDiff) / 1000 * _cfg.NetWorthCoefPer1000;
            return (1 + _cfg.TeamplayCoef * _teams[side].Teamplay) * (1 + Math.Clamp(nw, -_cfg.NetWorthCap, _cfg.NetWorthCap));
        }

        private double Atr(int i, Attribute[] set, Toggles tg)
        {
            var p = _players[i];
            double sum = 0;
            foreach (var a in set) sum += p.Attributes[a] + (a == Attribute.Mechanics ? _ego[i] : 0);
            var atr = sum / set.Length + _signature[i];
            if (!tg.NoComposure) atr += Composure(i);
            return atr;
        }

        /// <summary>Compostura em jogo decisivo ou com o time atrÃ¡s mais que o limite de NW (seÃ§Ã£o 7.3).</summary>
        private double Composure(int i)
        {
            var side = i / 5;
            var behind = (side == 0 ? -_nwDiff : _nwDiff) > _cfg.ComposureDeficit;
            if (!_setup.Decisive && !behind) return 0;
            var p = _players[i];
            var composure = p.Attributes[Attribute.Composure] - (behind && p.Has(Trait.Tilter) ? _cfg.TilterPenalty : 0);
            var mod = (composure - 10) * _cfg.ComposureCoef;
            if (behind)
            {
                var captain = _teams[side].Captain;
                var leadership = captain.Attributes[Attribute.Leadership] + (captain.Has(Trait.LiderNato) ? _cfg.LeaderBonus : 0);
                mod += (leadership - 10) * _cfg.LeadershipCoef;
            }
            return mod;
        }

        // ================= Estado: ouro, kills, torres =================

        private void AddGold(double t, int side, double amount, int[] recipients)
        {
            _nwDiff += side == 0 ? amount : -amount;
            _goldTimeline.Add((t, side == 0 ? amount : -amount));
            foreach (var r in recipients) _earned[r] += amount / recipients.Length;
        }

        private void Kill(double t, int killer, int victim, MatchEventKind? narrate, int lane)
        {
            var side = killer / 5;
            // Aegis: o dono (pos 1) volta uma vez.
            if (_aegisSide == victim / 5 && victim % 5 == 0)
            {
                _aegisSide = -1;
                return;
            }
            _kills[killer]++;
            _deaths[victim]++;
            _teamKills[side]++;
            _killLog.Add((t, side));
            AddGold(t, side, _cfg.KillGoldBase + _cfg.KillGoldPerMinute * t, [killer]);
            if (_narrator is null) return;
            if (_inLaning)
            {
                _laningKills.Add((t, killer, victim, narrate ?? MatchEventKind.LaneKill, lane >= 0 ? lane : LaneOf(victim)));
                return;
            }
            if (!_firstBlood)
            {
                _firstBlood = true;
                Narrate(t, MatchEventKind.FirstBlood, side, Vars(killer, victim, lane));
            }
            else if (narrate is { } kind)
                Narrate(t, kind, side, Vars(killer, victim, lane >= 0 ? lane : LaneOf(victim)));
        }

        private bool HasTowerToHit(int side)
        {
            var enemy = 1 - side;
            for (var l = 0; l < 3; l++) if (_towersDown[enemy, l] < 3) return true;
            return false;
        }

        /// <summary>Lane onde a prÃ³xima torre do <paramref name="defender"/> cai: continua o push jÃ¡ comeÃ§ado.</summary>
        private int NextTowerLane(int defender)
        {
            var lanes = Enumerable.Range(0, 3).Where(l => _towersDown[defender, l] < 3).ToList();
            if (lanes.Count == 0) return _rng.Next(0, 3);
            // Peso maior para a lane menos avançada: primeiro caem as T1, depois as T2 (TowerSpread > 0).
            var pick = PickWeighted(lanes.Count, i => Math.Pow(1 + _towersDown[defender, lanes[i]], -_cfg.TowerSpread));
            return lanes[pick];
        }

        private void DestroyTower(double t, int attacker, int lane, MatchEventKind? narrate)
        {
            var defender = 1 - attacker;
            if (_towersDown[defender, lane] >= 3) return;
            var tier = _towersDown[defender, lane]++;
            AddGold(t, attacker, _cfg.TowerGold[tier], Side(attacker));
            if (narrate is { } kind) Narrate(t, kind, attacker, new() { ["lane"] = LaneName[lane], ["tier"] = TierName[tier] });
        }

        private bool HighGroundOpen(int attacker)
        {
            var defender = 1 - attacker;
            for (var l = 0; l < 3; l++) if (_towersDown[defender, l] == 3) return true;
            return false;
        }

        private int RaxDown(int defender)
        {
            var n = 0;
            for (var l = 0; l < 3; l++) if (_raxDown[defender, l]) n++;
            return n;
        }

        /// <summary>Lane com T3 caÃ­da e barracks de pÃ©; âˆ’1 se sÃ³ falta o Ancient.</summary>
        private int SiegeLane(int defender)
        {
            for (var l = 0; l < 3; l++) if (_towersDown[defender, l] == 3 && !_raxDown[defender, l]) return l;
            return -1;
        }

        // ================= Auxiliares =================

        private static int[] Side(int side) => side == 0 ? [0, 1, 2, 3, 4] : [5, 6, 7, 8, 9];

        private static Attribute[][] Repeat(Attribute[] set, int n = 5) => Enumerable.Repeat(set, n).ToArray();

        private int PickVictim(int[] candidates)
        {
            var idx = PickWeighted(candidates.Length, j => 1 / Math.Pow(_players[candidates[j]].Attributes[Attribute.Positioning], 1.5));
            return candidates[idx];
        }

        private List<int> PickVictims(int side, int n)
        {
            var pool = Side(side).ToList();
            var result = new List<int>();
            for (var k = 0; k < n && pool.Count > 0; k++)
            {
                var v = PickVictim([.. pool]);
                result.Add(v);
                pool.Remove(v);
            }
            return result;
        }

        private int PickWeighted(int count, Func<int, double> weight)
        {
            double total = 0;
            for (var i = 0; i < count; i++) total += weight(i);
            var u = _rng.NextDouble() * total;
            for (var i = 0; i < count; i++)
            {
                u -= weight(i);
                if (u <= 0) return i;
            }
            return count - 1;
        }

        private int Binomial(int n, double p)
        {
            var k = 0;
            for (var i = 0; i < n; i++) if (_rng.NextDouble() < p) k++;
            return k;
        }

        private int Poisson(double lambda)
        {
            var l = Math.Exp(-lambda);
            var k = 0;
            var p = 1.0;
            do { k++; p *= _rng.NextDouble(); } while (p > l && k < 50);
            return k - 1;
        }

        private string Label(int i) => $"{_meta.Names[_hero[i]]} ({_players[i].Nick})";

        private Dictionary<string, string> Vars(int player, int victim = -1, int lane = -1)
        {
            var d = new Dictionary<string, string> { ["player"] = Label(player), ["hero"] = _meta.Names[_hero[player]], ["nick"] = _players[player].Nick };
            if (victim >= 0) d["victim"] = Label(victim);
            if (lane >= 0) d["lane"] = LaneName[lane];
            return d;
        }

        private static Dictionary<string, string> Merge(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            foreach (var (k, v) in b) a[k] = v;
            return a;
        }

        /// <summary>
        /// Placar e ouro de cada evento contados pelo minuto dele: as kills da fase de rotas são narradas todas no fim
        /// da fase, então o retrato do momento da narração já teria o total.
        /// </summary>
        private List<MatchEvent> WithScoreByTime(IEnumerable<MatchEvent> events)
        {
            var kills = _killLog.OrderBy(k => k.T).ToList();
            var gold = _goldTimeline.OrderBy(g => g.T).ToList();
            int ki = 0, gi = 0, r = 0, d = 0;
            double nw = 0;
            var result = new List<MatchEvent>();
            foreach (var e in events)
            {
                for (; ki < kills.Count && kills[ki].T <= e.Minute; ki++) { if (kills[ki].Side == 0) r++; else d++; }
                for (; gi < gold.Count && gold[gi].T <= e.Minute; gi++) nw += gold[gi].Delta;
                result.Add(e with { Score = [r, d], NetWorthDiff = nw });
            }
            return result;
        }

        private void Narrate(double t, MatchEventKind kind, int side, Dictionary<string, string> vars)
        {
            if (_narrator is null) return;
            vars["time"] = _teams[side].Name;
            vars["enemy"] = _teams[1 - side].Name;
            _events.Add(new MatchEvent(t, kind, side, _narrator.Line(kind, vars)));
        }

        private MatchResult BuildResult()
        {
            var gold10 = _goldTimeline.Where(g => g.T <= 10).Sum(g => g.Delta);
            double? gold20 = _t >= 20 ? _goldTimeline.Where(g => g.T <= 20).Sum(g => g.Delta) : null;
            var report = _factors.Report();
            var info = new MatchContextInfo(_lanesLost,
                [_players.Take(5).Average(p => p.Fatigue), _players.Skip(5).Average(p => p.Fatigue)]);
            var key = FactorTracker.KeyFactorFor(1 - _winner, report, _setup.Draft, info);
            return new MatchResult
            {
                Winner = _winner,
                DurationMin = Math.Round(_t, 2),
                Kills = [.. _teamKills],
                Gold10 = gold10,
                Gold20 = gold20,
                FirstRoshanMin = _firstRoshan,
                FinalNetWorthDiff = _nwDiff,
                Events = WithScoreByTime(_events.OrderBy(e => e.Minute)),
                Players = Enumerable.Range(0, 10).Select(i => new PlayerLine(i / 5, i % 5, _players[i].Nick, _hero[i], _kills[i], _deaths[i],
                    Math.Round(_cfg.PassiveGpm[i % 5] * _t + _earned[i]))).ToList(),
                Factors = report,
                KeyFactor = key,
                Draft = _setup.Draft,
                Seed = _setup.Seed,
            };
        }
    }
}
