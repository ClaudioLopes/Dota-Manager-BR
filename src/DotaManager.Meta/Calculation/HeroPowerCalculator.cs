using DotaManager.Domain.Meta;
using DotaManager.Meta.OpenDota;

namespace DotaManager.Meta.Calculation;

/// <summary>Seção 3.1: força base do herói a partir de presença pro, winrate pro e winrate em alto MMR.</summary>
public static class HeroPowerCalculator
{
    public const string ImageCdn = "https://cdn.cloudflare.steamstatic.com";

    public static List<HeroMeta> Compute(IReadOnlyList<HeroStatDto> stats)
    {
        var heroes = stats.Select(ToHeroMeta).ToList();
        if (heroes.Count == 0) return heroes;

        var totalPicks = stats.Sum(s => s.ProPick ?? 0);
        var proMatches = Math.Max(1.0, totalPicks / 10.0);

        for (var i = 0; i < heroes.Count; i++)
        {
            var s = stats[i];
            var h = heroes[i];
            h.WrPro = MetaMath.Smoothed(s.ProWin ?? 0, s.ProPick ?? 0, 20, 40);
            h.Presence = ((s.ProPick ?? 0) + (s.ProBan ?? 0)) / proMatches;
            var highPicks = (s.Pick7 ?? 0) + (s.Pick8 ?? 0);
            h.WrHigh = highPicks == 0 ? 0.5 : ((s.Win7 ?? 0) + (s.Win8 ?? 0)) / (double)highPicks;
        }

        ApplyScores(heroes);
        return heroes;
    }

    /// <summary>Recalcula MetaScore, HeroPower e Tier a partir de Presence/WrPro/WrHigh já preenchidos.</summary>
    public static void ApplyScores(List<HeroMeta> heroes)
    {
        var zPresence = MetaMath.ZScores(heroes.Select(h => h.Presence).ToList());
        var zPro = MetaMath.ZScores(heroes.Select(h => h.WrPro).ToList());
        var zHigh = MetaMath.ZScores(heroes.Select(h => h.WrHigh).ToList());

        for (var i = 0; i < heroes.Count; i++)
        {
            heroes[i].MetaScore = 0.45 * zPresence[i] + 0.35 * zPro[i] + 0.20 * zHigh[i];
            heroes[i].HeroPower = PowerFromScore(heroes[i].MetaScore);
        }

        AssignTiers(heroes);
    }

    public static double PowerFromScore(double metaScore) => Math.Clamp(50 + 12 * metaScore, 20, 90);

    /// <summary>Tier pelo percentil do MetaScore: S top 8%, A 8–25%, B 25–60%, C 60–85%, D resto.</summary>
    public static void AssignTiers(List<HeroMeta> heroes)
    {
        var ordered = heroes.OrderByDescending(h => h.MetaScore).ThenBy(h => h.HeroId).ToList();
        var n = ordered.Count;
        for (var rank = 0; rank < n; rank++)
        {
            var pct = (double)rank / n;
            ordered[rank].Tier = pct switch
            {
                < 0.08 => HeroTier.S,
                < 0.25 => HeroTier.A,
                < 0.60 => HeroTier.B,
                < 0.85 => HeroTier.C,
                _ => HeroTier.D,
            };
        }
    }

    private static HeroMeta ToHeroMeta(HeroStatDto s) => new()
    {
        HeroId = s.Id,
        Name = s.LocalizedName,
        ImgUrl = ImageUrl(s.Img),
        IconUrl = ImageUrl(s.Icon),
        Roles = [.. s.Roles],
        PrimaryAttr = s.PrimaryAttr,
        AttackType = s.AttackType,
        ProPick = s.ProPick ?? 0,
        ProWin = s.ProWin ?? 0,
        ProBan = s.ProBan ?? 0,
    };

    private static string ImageUrl(string path) =>
        string.IsNullOrEmpty(path) ? "" : ImageCdn + path.TrimEnd('?');
}
