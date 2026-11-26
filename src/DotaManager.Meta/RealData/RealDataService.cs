using DotaManager.Domain.Draft;
using DotaManager.Domain.Calibration;
using DotaManager.Domain.Meta;
using DotaManager.Meta.Calculation;
using DotaManager.Meta.OpenDota;
using Microsoft.Extensions.Logging;

namespace DotaManager.Meta.RealData;

public sealed record RealDataResult(
    CalibrationTargets Calibration,
    DraftPriors DraftPriors,
    TeamStyles TeamStyles,
    IReadOnlyList<(string Sequence, int Count)> CommonDraftSequences,
    int DraftsUsed);

/// <summary>Fase 1.5 (DESIGN.md seção 11): baixa partidas reais e calcula os três arquivos derivados.</summary>
public sealed class RealDataService(IOpenDotaClient client, TimeProvider time, ILogger<RealDataService> log)
{
    /// <summary>Mínimo de partidas para um patch valer sozinho; abaixo disso entra o patch anterior (11.1).</summary>
    public const int MinMatchesForPatch = 300;

    public async Task<RealDataResult> RunAsync(
        string dataDir, MetaSnapshot meta, IReadOnlyList<DraftStep> order,
        int maxMatches, bool offline, CancellationToken ct = default)
    {
        var patches = offline
            ? [meta.Patch, PreviousPatchName(meta.Patch)]
            : (await client.GetPatchesAsync(ct)).OrderBy(p => p.Id).Select(p => p.Name).TakeLast(2).Reverse().ToList();
        var current = patches[0];

        var cur = await LoadPatchAsync(dataDir, current, maxMatches, offline, ct);
        var sets = new List<(string Patch, RealDataSet Data)> { (current, cur) };
        if (cur.Matches.Count < MinMatchesForPatch && patches.Count > 1)
        {
            log.LogInformation("Patch {Patch} tem só {N} partidas; incluindo {Prev}", current, cur.Matches.Count, patches[1]);
            sets.Add((patches[1], await LoadPatchAsync(dataDir, patches[1], maxMatches, offline, ct)));
        }

        var now = time.GetUtcNow();
        var all = new RealDataSet(
            sets.Select(s => s.Patch).ToList(),
            sets.SelectMany(s => s.Data.Matches).ToList(),
            sets.SelectMany(s => s.Data.PicksBans).ToList());
        var allDrafts = all.CompleteDrafts(order.Count);

        var calibration = CalibrationTargetsCalculator.Compute(all, allDrafts, now);
        var styles = TeamStyleCalculator.Compute(all, meta.Heroes, now);

        var priors = DraftPriorsCalculator.Compute(current, cur.CompleteDrafts(order.Count), order, meta.Heroes, now);
        if (sets.Count > 1)
        {
            var prev = sets[1].Data;
            var prevPriors = DraftPriorsCalculator.Compute(sets[1].Patch, prev.CompleteDrafts(order.Count), order, meta.Heroes, now);
            priors = DraftPriorsCalculator.Blend(prevPriors, priors, SnapshotBlender.WeightFor(priors.MatchCount))
                with { DraftOrderAgreement = Math.Round(DraftPriorsCalculator.Agreement(allDrafts, order), 4) };
        }

        return new RealDataResult(calibration, priors, styles, DraftPriorsCalculator.MostCommonSequences(allDrafts), allDrafts.Count);
    }

    private async Task<RealDataSet> LoadPatchAsync(string dataDir, string patch, int maxMatches, bool offline, CancellationToken ct)
    {
        if (offline)
        {
            var raw = await RealDataFiles.LoadRawAsync(dataDir, patch, ct)
                      ?? throw new FileNotFoundException($"Sem dados brutos em {RealDataFiles.RawDir(dataDir, patch)}; rode sem --offline");
            return new RealDataSet([patch], raw.Matches, raw.PicksBans);
        }

        var matches = await client.GetRealMatchesAsync(patch, maxMatches, ct);
        var picks = await client.GetPicksBansAsync(matches.Select(m => m.MatchId).ToList(), ct);
        await RealDataFiles.SaveRawAsync(dataDir, patch, matches, picks, ct);
        log.LogInformation("Patch {Patch}: {M} partidas e {P} picks/bans baixados", patch, matches.Count, picks.Count);
        return new RealDataSet([patch], matches, picks);
    }

    /// <summary>"7.42" → "7.41"; usado só no modo offline.</summary>
    public static string PreviousPatchName(string patch)
    {
        var parts = patch.Split('.');
        return parts.Length == 2 && int.TryParse(parts[1], out var minor) ? $"{parts[0]}.{minor - 1:00}" : patch;
    }

    /// <summary>Confere o resumo do explorer contra GET /matches/{id} em algumas partidas.</summary>
    public async Task<IReadOnlyList<string>> VerifyAsync(IReadOnlyList<RealMatchRow> sample, IReadOnlyList<PickBanRow> picksBans, CancellationToken ct = default)
    {
        var lines = new List<string>();
        foreach (var row in sample)
        {
            var d = await client.GetMatchAsync(row.MatchId, ct);
            var rosh = d.Objectives?.Where(o => o.Type == "CHAT_MESSAGE_ROSHAN_KILL").Select(o => (int?)o.Time).Min();
            var gold10 = d.RadiantGoldAdv is { Count: > 10 } g ? g[10] : (int?)null;
            var explorerPb = picksBans.Where(p => p.MatchId == row.MatchId).OrderBy(p => p.Ord)
                .Select(p => (p.IsPick, p.HeroId, p.Team)).ToList();
            var detailPb = (d.PicksBans ?? []).OrderBy(p => p.Order).Select(p => (p.IsPick, p.HeroId, p.Team)).ToList();

            var checks = new (string Name, bool Ok, string Detail)[]
            {
                ("duração", d.Duration == row.Duration, $"{d.Duration}s"),
                ("vencedor", d.RadiantWin == row.RadiantWin, d.RadiantWin ? "Radiant" : "Dire"),
                ("placar", d.RadiantScore == row.RadiantScore && d.DireScore == row.DireScore, $"{d.RadiantScore}x{d.DireScore}"),
                ("ouro aos 10", gold10 == row.Gold10, $"{gold10}"),
                ("1º Roshan", rosh == row.FirstRoshan, rosh is null ? "-" : $"{rosh / 60}:{rosh % 60:00}"),
                ("draft", explorerPb.SequenceEqual(detailPb), $"{detailPb.Count} passos"),
            };
            var bad = checks.Where(c => !c.Ok).Select(c => c.Name).ToList();
            lines.Add($"{row.MatchId}: " + string.Join(", ", checks.Select(c => $"{c.Name} {c.Detail}{(c.Ok ? "" : " (DIFERENTE)")}"))
                      + (bad.Count == 0 ? " → OK" : $" → {bad.Count} divergência(s)"));
        }
        return lines;
    }
}
