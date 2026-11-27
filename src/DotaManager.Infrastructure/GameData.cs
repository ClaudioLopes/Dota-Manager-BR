using DotaManager.Domain.Calibration;
using DotaManager.Domain.Meta;
using DotaManager.Meta.RealData;
using DotaManager.Simulation.Career;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Meta;

namespace DotaManager.Infrastructure;

/// <summary>Carrega os arquivos de /data (balanceamento, draft, nomes, arquétipos, priors) e monta o contexto da carreira.</summary>
public static class GameData
{
    /// <summary>Pasta data: a configurada, a do repositório (rodando do código) ou a copiada para a saída.</summary>
    public static string ResolveDataDir(string? configured, string contentRoot)
    {
        foreach (var dir in new[] { configured, Path.Combine(contentRoot, "..", "..", "data"), Path.Combine(AppContext.BaseDirectory, "data") })
            if (!string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "draft-order.json")))
                return Path.GetFullPath(dir);
        throw new DirectoryNotFoundException("Pasta data com draft-order.json não encontrada (configure Data:Path).");
    }

    public static async Task<CareerContext> LoadAsync(string dataDir, MetaSnapshot snapshot, CancellationToken ct = default)
    {
        string F(string name) => Path.Combine(dataDir, name);
        async Task<string> Text(string name) => await File.ReadAllTextAsync(F(name), ct);

        var priorsPath = F($"draft-priors-{snapshot.Patch}.json");
        var priors = File.Exists(priorsPath) ? await RealDataFiles.LoadAsync<DraftPriors>(priorsPath, ct) : null;
        var styles = File.Exists(F("team-styles.json")) ? await RealDataFiles.LoadAsync<TeamStyles>(F("team-styles.json"), ct) : null;
        var reserved = File.Exists(F("reserved-nicks.json"))
            ? (await RealDataFiles.LoadAsync<List<string>>(F("reserved-nicks.json"), ct)).ToHashSet()
            : [];

        return new CareerContext(
            new MetaContext(snapshot, priors),
            BalanceConfig.FromJson(await Text("balance.json")),
            CareerConfig.FromJson(await Text("career.json")),
            await RealDataFiles.LoadDraftOrderAsync(F("draft-order.json"), ct),
            PositionWeights.FromJson(await Text("position-weights.json")),
            ArchetypeFile.FromJson(await Text("archetypes.json")),
            NameData.FromJson(await Text("names.json")),
            reserved,
            styles);
    }
}
