using DotaManager.Domain.Draft;
using System.Text.Json;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Meta.RealData;

/// <summary>Leitura e escrita dos arquivos da Fase 1.5 em /data.</summary>
public static class RealDataFiles
{
    private sealed record DraftOrderFile(List<DraftStep> Steps);

    public static async Task<IReadOnlyList<DraftStep>> LoadDraftOrderAsync(string path, CancellationToken ct = default)
    {
        var file = JsonSerializer.Deserialize<DraftOrderFile>(await File.ReadAllTextAsync(path, ct), MetaSnapshotJson.Options)
                   ?? throw new InvalidDataException($"{path} vazio");
        return file.Steps;
    }

    public static async Task SaveAsync<T>(T value, string path, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(value, MetaSnapshotJson.Options), ct);
    }

    public static async Task<T> LoadAsync<T>(string path, CancellationToken ct = default) =>
        JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path, ct), MetaSnapshotJson.Options)
        ?? throw new InvalidDataException($"{path} vazio");

    public static string RawDir(string dataDir, string patch) => Path.Combine(dataDir, "real-matches", patch);

    /// <summary>JSON bruto baixado do explorer (data/real-matches/{patch}/), fora do repositório.</summary>
    public static async Task SaveRawAsync(string dataDir, string patch, IReadOnlyList<RealMatchRow> matches,
        IReadOnlyList<PickBanRow> picksBans, CancellationToken ct = default)
    {
        var dir = RawDir(dataDir, patch);
        await SaveAsync(matches, Path.Combine(dir, "matches.json"), ct);
        await SaveAsync(picksBans, Path.Combine(dir, "picks_bans.json"), ct);
    }

    public static async Task<(List<RealMatchRow> Matches, List<PickBanRow> PicksBans)?> LoadRawAsync(
        string dataDir, string patch, CancellationToken ct = default)
    {
        var dir = RawDir(dataDir, patch);
        var m = Path.Combine(dir, "matches.json");
        var p = Path.Combine(dir, "picks_bans.json");
        if (!File.Exists(m) || !File.Exists(p)) return null;
        return (await LoadAsync<List<RealMatchRow>>(m, ct), await LoadAsync<List<PickBanRow>>(p, ct));
    }
}
