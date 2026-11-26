using System.Text.Json;
using DotaManager.Infrastructure;
using DotaManager.Infrastructure.Jobs;
using DotaManager.Infrastructure.Persistence;
using DotaManager.Meta;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DotaManager.Tests.Meta;

/// <summary>Critério de saída da Fase 0: o seed tem todos os heróis com HeroPower, tier e curva.</summary>
public class SeedAndDataFileTests
{
    [Fact]
    public async Task Seed_TemTodosOsHeroisComForcaTierECurva()
    {
        var seed = await MetaSnapshotJson.LoadAsync(TestPaths.Data("seed-meta.json"));
        Assert.False(string.IsNullOrWhiteSpace(seed.Patch));
        Assert.True(seed.Heroes.Count >= 120, $"Só {seed.Heroes.Count} heróis no seed");
        Assert.Equal(seed.Heroes.Count, seed.Heroes.Select(h => h.HeroId).Distinct().Count());
        Assert.All(seed.Heroes, h =>
        {
            Assert.False(string.IsNullOrWhiteSpace(h.Name));
            Assert.InRange(h.HeroPower, 20, 90);
            Assert.InRange(h.CurveEarly, 0.5, 1.5);
            Assert.InRange(h.CurveMid, 0.5, 1.5);
            Assert.InRange(h.CurveLate, 0.5, 1.5);
            Assert.Equal(1.0, h.PositionDistribution.Sum(), 2);
            Assert.NotEmpty(h.ViablePositions());
            Assert.StartsWith("https://cdn.cloudflare.steamstatic.com", h.ImgUrl);
        });
        Assert.Contains(seed.Heroes, h => h.Tier == DotaManager.Domain.Meta.HeroTier.S);
        Assert.NotEmpty(seed.Pairs);
    }

    /// <summary>
    /// Posições que qualquer fã reconhece como erradas (revisão manual da Fase 2): carry de safe lane não é pos 3,
    /// offlaner não é pos 1.
    /// </summary>
    [Theory]
    [InlineData("Spectre", 3)]
    [InlineData("Phantom Assassin", 3)]
    [InlineData("Troll Warlord", 3)]
    [InlineData("Dark Seer", 1)]
    [InlineData("Timbersaw", 1)]
    public async Task Seed_HeroiNaoEhViavelEmPosicaoAbsurda(string hero, int position)
    {
        var seed = await MetaSnapshotJson.LoadAsync(TestPaths.Data("seed-meta.json"));
        var h = seed.Heroes.Single(x => x.Name == hero);
        Assert.False(h.IsViableAt(position),
            $"{hero} com {h.PositionDistribution[position - 1]:P0} na pos {position}: " + string.Join(" / ", h.PositionDistribution.Select(d => $"{d:P0}")));
    }

    [Fact]
    public async Task Seed_CarregaNoSqliteEVolta()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await using var db = new DotaManagerDbContext(new DbContextOptionsBuilder<DotaManagerDbContext>().UseSqlite(conn).Options);
        var store = new EfMetaSnapshotStore(db);

        Assert.True(await SeedMetaInitializer.EnsureSeededAsync(db, store, TestPaths.Data("seed-meta.json")));
        Assert.False(await SeedMetaInitializer.EnsureSeededAsync(db, store, TestPaths.Data("seed-meta.json")));

        var seed = await MetaSnapshotJson.LoadAsync(TestPaths.Data("seed-meta.json"));
        var loaded = await store.GetLatestAsync();
        Assert.NotNull(loaded);
        Assert.Equal(seed.Heroes.Count, loaded.Heroes.Count);
        Assert.Equal(seed.Pairs.Count, loaded.Pairs.Count);
        var hero = loaded.Heroes.First();
        Assert.Equal(seed.FindHero(hero.HeroId)!.Roles, hero.Roles);
        Assert.Equal(seed.FindHero(hero.HeroId)!.PositionDistribution, hero.PositionDistribution);
    }

    [Fact]
    public void DraftOrder_7Bans5PicksPorTime()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(TestPaths.Data("draft-order.json")));
        var steps = doc.RootElement.GetProperty("steps").EnumerateArray()
            .Select(s => (Team: s.GetProperty("team").GetString(), Action: s.GetProperty("action").GetString())).ToList();
        Assert.Equal(24, steps.Count);
        foreach (var team in new[] { "A", "B" })
        {
            Assert.Equal(7, steps.Count(s => s.Team == team && s.Action == "ban"));
            Assert.Equal(5, steps.Count(s => s.Team == team && s.Action == "pick"));
        }
    }

    [Fact]
    public void PositionWeights_CadaPosicaoSomaUm()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(TestPaths.Data("position-weights.json")));
        var positions = doc.RootElement.GetProperty("positions");
        for (var p = 1; p <= 5; p++)
        {
            var weights = positions.GetProperty(p.ToString()).EnumerateObject().Select(w => w.Value.GetDouble()).ToList();
            Assert.Equal(12, weights.Count);
            Assert.Equal(1.0, weights.Sum(), 6);
        }
    }

    [Theory]
    [InlineData("2026-11-26T03:00:00Z", "2026-11-26T05:00:00Z")]
    [InlineData("2026-11-26T05:00:00Z", "2026-11-27T05:00:00Z")]
    [InlineData("2026-11-26T20:00:00Z", "2026-11-27T05:00:00Z")]
    public void MetaSyncJob_RodaTodoDiaAs5Utc(string now, string expected)
    {
        Assert.Equal(DateTimeOffset.Parse(expected), MetaSyncCoordinator.NextRun(DateTimeOffset.Parse(now)));
    }
}
