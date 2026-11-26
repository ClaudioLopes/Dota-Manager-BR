using DotaManager.Meta;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// DotaManager.DataLab — ferramenta offline (fora do deploy).
// Uso:
//   dotnet run --project src/DotaManager.DataLab -- sync-meta [--out data/seed-meta.json] [--max-matches 3000] [--api-key KEY]
//   dotnet run --project src/DotaManager.DataLab -- tier-list [--in data/seed-meta.json]

var command = args.FirstOrDefault() ?? "help";
string Arg(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

switch (command)
{
    case "sync-meta":
        return await SyncMeta();
    case "tier-list":
        return await TierList();
    default:
        Console.WriteLine("Comandos: sync-meta [--out caminho] [--max-matches N] [--api-key KEY] | tier-list [--in caminho]");
        return command == "help" ? 0 : 1;
}

async Task<int> SyncMeta()
{
    var output = Arg("--out", Path.Combine("data", "seed-meta.json"));
    var maxMatches = int.Parse(Arg("--max-matches", "3000"));
    var apiKey = Arg("--api-key", Environment.GetEnvironmentVariable("OPENDOTA_API_KEY") ?? "");

    var services = new ServiceCollection()
        .AddLogging(b => b.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; }).SetMinimumLevel(LogLevel.Information)
            .AddFilter("System.Net.Http", LogLevel.Warning).AddFilter("Polly", LogLevel.Warning))
        .AddOpenDotaMeta(o => o.ApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey)
        .BuildServiceProvider();

    var sync = services.GetRequiredService<MetaSyncService>();
    var result = await sync.FullSyncAsync(previous: null, new MetaSyncOptions { MaxMatchesPerPatch = maxMatches });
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
    var snapshot = await MetaSnapshotJson.LoadAsync(Arg("--in", Path.Combine("data", "seed-meta.json")));
    PrintTiers(snapshot);
    return 0;
}

static void PrintTiers(DotaManager.Domain.Meta.MetaSnapshot snapshot)
{
    Console.WriteLine($"Tier list — patch {snapshot.Patch}");
    foreach (var group in snapshot.Heroes.GroupBy(h => h.Tier).OrderBy(g => g.Key))
    {
        var names = group.OrderByDescending(h => h.HeroPower).Select(h => $"{h.Name} ({h.HeroPower:0})");
        Console.WriteLine($"{group.Key}: {string.Join(", ", names)}");
    }
}
