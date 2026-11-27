using System.Diagnostics;
using System.Text;
using DotaManager.Domain.Calibration;
using DotaManager.Domain.Draft;
using DotaManager.Domain.Meta;
using DotaManager.Meta;
using DotaManager.Meta.OpenDota;
using DotaManager.Meta.RealData;
using DotaManager.Simulation.Calibration;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Match;
using DotaManager.Simulation.Meta;
using DotaManager.Simulation.Players;
using DotaManager.Simulation.Random;

// SimRunner — harness de calibração do motor (DESIGN.md 7.8 e 11.5).
//   dotnet run --project src/DotaManager.SimRunner -c Release -- --matches 10000
// Opções: --only scenarios|targets|backtest   --backtest-games 300  --sims 200  --seed 1
//         --sample 20 --out samples.md   (partidas narradas para leitura)
//         --dump-balance                  (grava os padrões do código em data/balance.json)

Console.OutputEncoding = Encoding.UTF8;
string Arg(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

var dataDir = Arg("--data", "data");
var matches = int.Parse(Arg("--matches", "10000"));
var seed = int.Parse(Arg("--seed", "1"));
var only = Arg("--only", "all");
string DataFile(string name) => Path.Combine(dataDir, name);

if (args.Contains("--dump-balance"))
{
    await File.WriteAllTextAsync(DataFile("balance.json"), new BalanceConfig().ToJson());
    Console.WriteLine($"Gravado {DataFile("balance.json")}");
    return 0;
}

var snapshot = await MetaSnapshotJson.LoadAsync(DataFile("seed-meta.json"));
var priorsPath = DataFile($"draft-priors-{snapshot.Patch}.json");
var priors = File.Exists(priorsPath) ? await RealDataFiles.LoadAsync<DraftPriors>(priorsPath) : null;
var balanceNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(DataFile("balance.json")))!;
// --set match.k=18 --set draft.lambda=1.5 : muda uma constante só nesta execução (para calibrar).
// --set career.ai.maxExcessShare=0.5 : o mesmo para o career.json.
var careerNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(DataFile("career.json")))!;
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] != "--set") continue;
    var (path, value) = (args[i + 1].Split('=')[0].Split('.'), args[i + 1].Split('=')[1]);
    var node = balanceNode;
    if (path[0] == "career") { node = careerNode; path = path[1..]; }
    foreach (var part in path[..^1]) node = node[part]!;
    node[path[^1]] = System.Text.Json.Nodes.JsonValue.Create(double.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
}
var balance = BalanceConfig.FromJson(balanceNode.ToJsonString());
if (args.Contains("--save-balance"))
{
    // Grava o balance atual com os --set aplicados (todos os campos, inclusive os que o arquivo não tinha).
    await File.WriteAllTextAsync(DataFile("balance.json"), balance.ToJson());
    Console.WriteLine($"Gravado {DataFile("balance.json")} com os --set desta execução");
}
var order = await RealDataFiles.LoadDraftOrderAsync(DataFile("draft-order.json"));
var meta = new MetaContext(snapshot, priors);
var harness = new SimHarness(meta, balance, order);
var styles = File.Exists(DataFile("team-styles.json")) ? await RealDataFiles.LoadAsync<TeamStyles>(DataFile("team-styles.json")) : null;
var archetypes = ArchetypeFile.FromJson(await File.ReadAllTextAsync(DataFile("archetypes.json")));
var names = NameData.FromJson(await File.ReadAllTextAsync(DataFile("names.json")));
var reserved = File.Exists(DataFile("reserved-nicks.json"))
    ? (await RealDataFiles.LoadAsync<List<string>>(DataFile("reserved-nicks.json"))).ToHashSet()
    : [];

Console.WriteLine($"Patch {meta.Patch}, {meta.Count} heróis, priors de draft: {(priors is null ? "não" : "sim")}, k = {balance.Match.K}");
var allPassed = true;
var sw = Stopwatch.StartNew();

if (args.Contains("--dump-career"))
{
    await File.WriteAllTextAsync(DataFile("career.json"), new CareerConfig().ToJson());
    Console.WriteLine($"Gravado {DataFile("career.json")}");
    return 0;
}

if (Arg("--career", "0") is var seasonsArg && int.Parse(seasonsArg) > 0)
{
    var careerConfig = CareerConfig.FromJson(careerNode.ToJsonString());
    var weights = PositionWeights.FromJson(await File.ReadAllTextAsync(DataFile("position-weights.json")));
    var careerCtx = new DotaManager.Simulation.Career.CareerContext(meta, balance, careerConfig, order, weights, archetypes, names, reserved, styles);
    var watchArg = Arg("--watch", "");
    var ok = CareerRun.Run(careerCtx, int.Parse(seasonsArg), seed, Arg("--region", "SA"), watchArg.Length > 0 ? watchArg : null);
    return ok ? 0 : 1;
}

if (args.Contains("--debug-tiers"))
{
    var team = harness.SyntheticTeam("A", 12);
    foreach (var tier in new[] { HeroTier.S, HeroTier.C })
    {
        var picks = harness.TierPicks(tier);
        Console.WriteLine($"{tier}: " + string.Join(", ", picks.Select((h, slot) =>
            $"pos{slot + 1} {meta.Names[h]} HP {meta.Power[h]:0} domínio {team.Lineup[slot].MasteryOf(meta.HeroIds[h]):0} viável {meta.IsViable(h, slot + 1)} curva {meta.Curve[h, 1]:0.00}")));
    }
    var s = harness.TierPicks(HeroTier.S);
    var c = harness.TierPicks(HeroTier.C);
    var eng = new DotaManager.Simulation.Draft.DraftEngine(meta, balance.Draft, order, SimHarness.ToDraftTeam(team), SimHarness.ToDraftTeam(team), 0);
    var res = eng.Fixed(s, c);
    double Pairs(int[] own, int[] enemy, bool syn) => syn
        ? own.SelectMany((a, i) => own.Skip(i + 1).Select(b => meta.Synergy[a, b])).Sum()
        : own.SelectMany(a => enemy.Select(e => meta.Counter[a, e])).Sum();
    Console.WriteLine($"DraftScore S {res.Score[0]:0.0} (HP {Enumerable.Range(0, 5).Sum(i => eng.EffectivePower(0, s[i], i)):0.0}, sinergia {Pairs(s, c, true):0.00}, counter {Pairs(s, c, false):0.00}, comp {eng.CompositionScore(s):0})");
    Console.WriteLine($"DraftScore C {res.Score[1]:0.0} (HP {Enumerable.Range(0, 5).Sum(i => eng.EffectivePower(1, c[i], i)):0.0}, sinergia {Pairs(c, s, true):0.00}, counter {Pairs(c, s, false):0.00}, comp {eng.CompositionScore(c):0})");
    var all = Enumerable.Range(0, meta.Count).SelectMany(a => Enumerable.Range(0, meta.Count).Select(b => meta.Counter[a, b])).Where(v => v != 0).ToList();
    Console.WriteLine($"Counters não nulos: {all.Count}, |média| {all.Average(Math.Abs):0.000}, máx {all.Max():0.00}, mín {all.Min():0.00}");
    var syns = Enumerable.Range(0, meta.Count).SelectMany(a => Enumerable.Range(0, meta.Count).Select(b => meta.Synergy[a, b])).Where(v => v != 0).ToList();
    Console.WriteLine($"Sinergias não nulas: {syns.Count}, |média| {syns.Average(Math.Abs):0.000}, máx {syns.Max():0.00}, mín {syns.Min():0.00}");
    return 0;
}

// ---------- Cenários da seção 7.8 ----------
if (only is "all" or "scenarios")
{
    Console.WriteLine($"\nCenários (seção 7.8), {matches} partidas cada:");
    var checks = new List<ScenarioCheck>();

    double Winrate(Func<int, Matchup> m, int s) => harness.PlayMany(m, matches, s).Count(x => x.AWon) / (double)matches;

    var a12 = harness.SyntheticTeam("A", 12);
    var b12 = harness.SyntheticTeam("B", 12);
    checks.Add(new("Times idênticos", Winrate(_ => new Matchup(a12, b12), seed), 0.48, 0.52));
    checks.Add(new("A com overall +2", Winrate(_ => new Matchup(harness.SyntheticTeam("A", 14), b12), seed + 1), 0.62, 0.68));
    checks.Add(new("A com overall +5", Winrate(_ => new Matchup(harness.SyntheticTeam("A", 17), b12), seed + 2), 0.78, 0.85));
    var tierS = harness.TierPicks(HeroTier.S);
    var tierC = harness.TierPicks(HeroTier.C);
    checks.Add(new("Draft tier S contra C", Winrate(_ => new Matchup(a12, b12, tierS, tierC), seed + 3), 0.60, 0.66));
    checks.Add(new("A com fadiga média 80", Winrate(_ => new Matchup(harness.SyntheticTeam("A", 12, fatigue: 80), b12), seed + 4), 0.38, 0.44));

    foreach (var c in checks)
    {
        Console.WriteLine($"  {(c.Passed ? "OK  " : "FALHA")} {c.Name,-24} {c.WinrateA,6:P1}  (meta {c.Min:P0}–{c.Max:P0})");
        allPassed &= c.Passed;
    }
}

// ---------- Metas medidas em partidas reais (seção 11.2) ----------
if (only is "all" or "targets")
{
    var targets = await RealDataFiles.LoadAsync<CalibrationTargets>(DataFile("calibration-targets.json"));
    var league = LeagueMatchups(seed + 10);
    var played = harness.PlayMany(league, matches, seed + 10);
    var stats = SimStats.From(played);
    Console.WriteLine($"\nMetas de calibration-targets.json ({targets.MatchCount} partidas reais de {string.Join(", ", targets.Patches)}), {matches} simuladas:");
    foreach (var c in stats.Compare(targets))
    {
        Console.WriteLine($"  {(c.Passed ? "OK  " : "FALHA")} {c.Name,-26} sim {Fmt(c.Simulated),9}  real {Fmt(c.Real),9}  (±{Fmt(c.Tolerance)})");
        allPassed &= c.Passed;
    }
    Console.WriteLine($"  (amostra de viradas: 5k n={stats.Comeback5kN}, 10k n={stats.Comeback10kN}; Radiant vence {stats.RadiantWinrate:P1})");
}

// ---------- Backtest (seção 11.5) ----------
if (only is "all" or "backtest")
{
    var maxGames = int.Parse(Arg("--backtest-games", "300"));
    var games = maxGames > 0 ? await RealGames(maxGames) : [];
    if (maxGames == 0) { }
    else if (games.Count == 0)
        Console.WriteLine("\nBacktest: sem dados em data/real-matches (rode o DataLab real-data).");
    else
    {
        var sims = int.Parse(Arg("--sims", "200"));
        var report = Backtest.Run(harness, games, sims, seed: seed);
        Console.WriteLine($"\nBacktest (seção 11.5): {report.Games} partidas reais, {sims} simulações cada");
        Console.WriteLine($"  {(report.Passed ? "OK  " : "FALHA")} Acerto {report.Accuracy:P1} (meta 52–62%), Brier {report.Brier:0.000} (chute fixo {report.BaselineBrier:0.000})");
        foreach (var b in report.Calibration)
            Console.WriteLine($"       previsto {b.From:P0}–{b.To:P0}: {b.Games,4} jogos, média prevista {b.Predicted:P0}, Radiant venceu {b.Actual:P0}");
        allPassed &= report.Passed;
    }
}

// ---------- Partidas narradas para leitura ----------
if (Arg("--sample", "0") is var sampleArg && int.Parse(sampleArg) > 0)
{
    var n = int.Parse(sampleArg);
    var path = Arg("--out", "samples.md");
    await File.WriteAllTextAsync(path, Samples(n, seed + 100));
    Console.WriteLine($"\n{n} partidas narradas gravadas em {path}");
}

Console.WriteLine($"\n{(allPassed ? "Todas as metas passaram" : "Há metas fora da faixa")} ({sw.Elapsed.TotalSeconds:0.0} s)");
return allPassed ? 0 : 1;

// ================= Auxiliares =================

Func<int, Matchup> LeagueMatchups(int baseSeed)
{
    // Cada partida tem times próprios, gerados de forma determinística pelo índice.
    return i =>
    {
        var rng = new SeededRandom(baseSeed * 31 + i);
        var generator = new PlayerGenerator(meta, archetypes, names, reserved);
        return new Matchup(SimHarness.LeagueTeam(generator, rng, "Time A", styles), SimHarness.LeagueTeam(generator, rng, "Time B", styles));
    };
}

async Task<List<RealGame>> RealGames(int max)
{
    var result = new List<RealGame>();
    foreach (var patch in new[] { snapshot.Patch, RealDataService.PreviousPatchName(snapshot.Patch) })
    {
        var raw = await RealDataFiles.LoadRawAsync(dataDir, patch);
        if (raw is null) continue;
        var winners = raw.Value.Matches.Where(m => m.RadiantWin is not null).ToDictionary(m => m.MatchId, m => m.RadiantWin!.Value);
        foreach (var g in raw.Value.PicksBans.Where(p => p.IsPick).GroupBy(p => p.MatchId).OrderByDescending(g => g.Key))
        {
            var r = g.Where(p => p.Team == 0).Select(p => p.HeroId).ToArray();
            var d = g.Where(p => p.Team == 1).Select(p => p.HeroId).ToArray();
            if (r.Length == 5 && d.Length == 5 && winners.TryGetValue(g.Key, out var win))
                result.Add(new RealGame(g.Key, r, d, win, g.OrderBy(p => p.Ord).First().Team));
            if (result.Count >= max) return result;
        }
    }
    return result;
}

string Samples(int n, int baseSeed)
{
    var sb = new StringBuilder($"# {n} partidas simuladas — patch {meta.Patch}\n\n");
    string[] teamNames = ["Vortex Gaming", "Aurora Five", "Nightfall Esports", "Iron Lotus", "Cobalt Wolves", "Solar Drift", "Granite Owls", "Neon Tide"];
    for (var i = 0; i < n; i++)
    {
        var rng = new SeededRandom(baseSeed + i);
        var generator = new PlayerGenerator(meta, archetypes, names, reserved);
        var a = SimHarness.LeagueTeam(generator, rng, teamNames[(2 * i) % teamNames.Length], styles);
        var b = SimHarness.LeagueTeam(generator, rng, teamNames[(2 * i + 1) % teamNames.Length], styles);
        var firstPick = rng.Next(0, 2);
        var draft = new DotaManager.Simulation.Draft.DraftEngine(meta, balance.Draft, order, SimHarness.ToDraftTeam(a), SimHarness.ToDraftTeam(b), firstPick)
            .RunToEnd(rng);
        var r = MatchEngine.Simulate(new MatchSetup { Radiant = a, Dire = b, Draft = draft, Seed = rng.Next(0, int.MaxValue) }, meta, balance.Match);
        var teams = new[] { a, b };

        sb.AppendLine($"## Partida {i + 1}: {a.Name} (Radiant) x {b.Name} (Dire)\n");
        sb.AppendLine($"**Vencedor:** {teams[r.Winner].Name} em {Clock(r.DurationMin)} · placar {r.Kills[0]} x {r.Kills[1]} · first pick: {teams[firstPick].Name}\n");
        for (var s = 0; s < 2; s++)
        {
            var picks = Enumerable.Range(0, 5).Select(slot =>
            {
                var line = r.Players.First(p => p.Side == s && p.Slot == slot);
                return $"{slot + 1}. {meta.Names[line.HeroIndex]} ({line.Nick}) {line.Kills}/{line.Deaths}";
            });
            var bans = string.Join(", ", draft.Bans[s].Select(h => meta.Names[h]));
            sb.AppendLine($"- **{teams[s].Name}** (DraftScore {draft.Score[s]:0}): {string.Join(" · ", picks)}  \n  Bans: {bans}");
        }
        sb.AppendLine($"\n**{r.KeyFactor.Sentence}**\n");
        sb.AppendLine("```");
        foreach (var e in r.Events) sb.AppendLine(e.ToString());
        sb.AppendLine("```\n");
    }
    return sb.ToString();
}

static string Clock(double minutes) => $"{(int)minutes}:{(int)((minutes - Math.Floor(minutes)) * 60):00}";

static string Fmt(double v) => Math.Abs(v) < 1 ? $"{v:0.000}" : $"{v:0.0}";
