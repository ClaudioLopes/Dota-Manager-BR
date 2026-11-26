using DotaManager.Domain.Meta;
using DotaManager.Meta;
using DotaManager.Meta.RealData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// DotaManager.DataLab — ferramenta offline (fora do deploy). Comandos:
//   sync-meta  [--out data/seed-meta.json] [--max-matches 3000] [--api-key KEY]
//   tier-list  [--in data/seed-meta.json]
//   real-data  [--max-matches 1000] [--offline]   → calibration-targets.json, draft-priors-{patch}.json, team-styles.json
//   verify     [--sample 3]                        → confere o explorer contra GET /matches/{id}

var command = args.FirstOrDefault() ?? "help";
var dataDir = Arg("--data", "data");

string Arg(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

bool Flag(string name) => args.Contains(name);

ServiceProvider Services()
{
    var apiKey = Arg("--api-key", Environment.GetEnvironmentVariable("OPENDOTA_API_KEY") ?? "");
    return new ServiceCollection()
        .AddLogging(b => b.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; })
            .SetMinimumLevel(LogLevel.Information)
            .AddFilter("System.Net.Http", LogLevel.Warning)
            .AddFilter("Polly", LogLevel.Warning))
        .AddOpenDotaMeta(o => o.ApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey)
        .BuildServiceProvider();
}

return command switch
{
    "sync-meta" => await SyncMeta(),
    "tier-list" => await TierList(),
    "real-data" => await RealData(),
    "verify" => await Verify(),
    "reserved-nicks" => await ReservedNicks(),
    _ => Help(),
};

int Help()
{
    Console.WriteLine("Comandos: sync-meta | tier-list | real-data [--max-matches N] [--offline] | verify [--sample N]");
    return command == "help" ? 0 : 1;
}

async Task<int> SyncMeta()
{
    var output = Arg("--out", Path.Combine(dataDir, "seed-meta.json"));
    var maxMatches = int.Parse(Arg("--max-matches", "3000"));
    using var services = Services();
    var result = await services.GetRequiredService<MetaSyncService>()
        .FullSyncAsync(previous: null, new MetaSyncOptions { MaxMatchesPerPatch = maxMatches });
    var snapshot = result.Snapshot;
    snapshot.Source = "seed";
    await MetaSnapshotJson.SaveAsync(snapshot, output);

    Console.WriteLine($"Gravado {output}: patch {snapshot.Patch}, {snapshot.Heroes.Count} heróis, {snapshot.Pairs.Count} pares, " +
                      $"{snapshot.ProMatchCount} partidas pro, peso {snapshot.BlendWeight:0.00}, {result.Requests} requisições.");
    if (result.Report is { } report)
    {
        Console.WriteLine(report.Headline());
        Console.WriteLine(report.Body());
    }
    PrintTiers(snapshot);
    return 0;
}

async Task<int> TierList()
{
    PrintTiers(await MetaSnapshotJson.LoadAsync(Arg("--in", Path.Combine(dataDir, "seed-meta.json"))));
    return 0;
}

async Task<int> RealData()
{
    var meta = await MetaSnapshotJson.LoadAsync(Path.Combine(dataDir, "seed-meta.json"));
    var order = await RealDataFiles.LoadDraftOrderAsync(Path.Combine(dataDir, "draft-order.json"));
    var maxMatches = int.Parse(Arg("--max-matches", "1000"));
    using var services = Services();

    var r = await services.GetRequiredService<RealDataService>()
        .RunAsync(dataDir, meta, order, maxMatches, offline: Flag("--offline"));

    var priorsPath = Path.Combine(dataDir, $"draft-priors-{r.DraftPriors.Patch}.json");
    await RealDataFiles.SaveAsync(r.Calibration, Path.Combine(dataDir, "calibration-targets.json"));
    await RealDataFiles.SaveAsync(r.DraftPriors, priorsPath);
    await RealDataFiles.SaveAsync(r.TeamStyles, Path.Combine(dataDir, "team-styles.json"));

    var c = r.Calibration;
    Console.WriteLine();
    Console.WriteLine($"calibration-targets.json — {c.MatchCount} partidas ({string.Join(", ", c.Patches)})");
    Console.WriteLine($"  Duração: média {c.DurationMin.Mean:0.0} min, p10 {c.DurationMin.P10:0.0}, p90 {c.DurationMin.P90:0.0}");
    Console.WriteLine($"  Kills por partida: {c.KillsPerMatch.Mean:0.0} ± {c.KillsPerMatch.StdDev:0.0}");
    Console.WriteLine($"  Ouro aos 10 (Radiant): média {c.Gold10.Mean:0}, desvio {c.Gold10.StdDev:0}, |média| {c.AbsGold10.Mean:0}  (n={c.Gold10.Sample})");
    Console.WriteLine($"  Virada aos 20 min: 10k+ atrás {c.ComebackRate10kAt20.Value:P1} (n={c.ComebackRate10kAt20.Sample}), " +
                      $"5k+ atrás {c.ComebackRate5kAt20.Value:P1} (n={c.ComebackRate5kAt20.Sample})");
    Console.WriteLine($"  Winrate do first pick: {c.FirstPickWinrate.Value:P1} (n={c.FirstPickWinrate.Sample})");
    Console.WriteLine($"  1º Roshan: {c.FirstRoshanMin.Mean:0.0} min (n={c.FirstRoshanMin.Sample})");
    Console.WriteLine($"  Antes de 25 min: {c.Under25MinRate.Value:P1}; Radiant vence {c.RadiantWinrate.Value:P1}");

    var p = r.DraftPriors;
    Console.WriteLine($"{Path.GetFileName(priorsPath)} — {p.MatchCount} drafts, peso do patch {p.BlendWeight:0.00}");
    Console.WriteLine($"  Drafts que seguem data/draft-order.json: {p.DraftOrderAgreement:P1} de {r.DraftsUsed}");
    foreach (var (seq, n) in r.CommonDraftSequences)
        Console.WriteLine($"    {n,4}× {seq}");
    Console.WriteLine("  Mais banidos na fase 1: " + string.Join(", ",
        p.Heroes.OrderByDescending(h => h.BanRate[0]).Take(6).Select(h => $"{h.Name} {h.BanRate[0]:P0}")));
    Console.WriteLine("  Mais first picks: " + string.Join(", ",
        p.Heroes.OrderByDescending(h => h.FirstPickRate).Take(6).Select(h => $"{h.Name} {h.FirstPickRate:P0}")));

    var s = r.TeamStyles;
    Console.WriteLine($"team-styles.json — {s.Profiles.Count} perfis (times com {s.MinMatchesPerTeam}+ partidas): " +
                      string.Join(", ", s.Profiles.GroupBy(x => x.Label).Select(g => $"{g.Key} {g.Count()}")));

    if (c.MatchCount < 300) Console.WriteLine("ATENÇÃO: menos de 300 partidas; critério de saída da Fase 1.5 não atingido.");
    return 0;
}

async Task<int> Verify()
{
    var sampleSize = int.Parse(Arg("--sample", "3"));
    var meta = await MetaSnapshotJson.LoadAsync(Path.Combine(dataDir, "seed-meta.json"));
    var raw = await RealDataFiles.LoadRawAsync(dataDir, RealDataService.PreviousPatchName(meta.Patch))
              ?? await RealDataFiles.LoadRawAsync(dataDir, meta.Patch)
              ?? throw new FileNotFoundException("Rode real-data antes de verify");
    var rng = new Random(42); // amostra reprodutível
    var sample = raw.Matches.Where(m => m.Gold10 is not null).OrderBy(_ => rng.Next()).Take(sampleSize).ToList();

    using var services = Services();
    var lines = await services.GetRequiredService<RealDataService>().VerifyAsync(sample, raw.PicksBans);
    foreach (var line in lines) Console.WriteLine(line);
    return lines.All(l => l.EndsWith("OK")) ? 0 : 2;
}

// Seção 4.4: o gerador rejeita nicks iguais aos de pros reais. Só o hash vai para o repositório.
async Task<int> ReservedNicks()
{
    using var services = Services();
    var names = await services.GetRequiredService<DotaManager.Meta.OpenDota.IOpenDotaClient>().GetProPlayerNamesAsync();
    var hashes = names.Select(DotaManager.Simulation.Players.PlayerGenerator.NickHash).Distinct().OrderBy(h => h).ToList();
    await RealDataFiles.SaveAsync(hashes, Path.Combine(dataDir, "reserved-nicks.json"));
    Console.WriteLine($"Gravado reserved-nicks.json: {hashes.Count} hashes de {names.Count} nicks de pros");
    return 0;
}

static void PrintTiers(MetaSnapshot snapshot)
{
    Console.WriteLine($"Tier list — patch {snapshot.Patch}");
    foreach (var group in snapshot.Heroes.GroupBy(h => h.Tier).OrderBy(g => g.Key))
    {
        var names = group.OrderByDescending(h => h.HeroPower).Select(h => $"{h.Name} ({h.HeroPower:0})");
        Console.WriteLine($"{group.Key}: {string.Join(", ", names)}");
    }
}
