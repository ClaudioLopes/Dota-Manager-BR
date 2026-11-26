using System.Text.Json;
using DotaManager.Domain.Meta;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace DotaManager.Infrastructure.Persistence;

public sealed class DotaManagerDbContext(DbContextOptions<DotaManagerDbContext> options) : DbContext(options)
{
    public DbSet<MetaSnapshot> MetaSnapshots => Set<MetaSnapshot>();
    public DbSet<HeroMeta> HeroMetas => Set<HeroMeta>();
    public DbSet<HeroPair> HeroPairs => Set<HeroPair>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<MetaSnapshot>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Patch).HasMaxLength(16);
            e.Property(x => x.Source).HasMaxLength(16);
            // SQLite não ordena DateTimeOffset nativamente: guardar como ticks UTC.
            e.Property(x => x.CreatedAt).HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
            e.HasMany(x => x.Heroes).WithOne().HasForeignKey(h => h.MetaSnapshotId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Pairs).WithOne().HasForeignKey(p => p.MetaSnapshotId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<HeroMeta>(e =>
        {
            e.HasKey(x => new { x.MetaSnapshotId, x.HeroId });
            e.Property(x => x.Tier).HasConversion<string>().HasMaxLength(1);
            e.Property(x => x.Roles).HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>(),
                new ValueComparer<List<string>>((a, c) => a!.SequenceEqual(c!), v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s)), v => v.ToList()));
            e.Property(x => x.PositionDistribution).HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => JsonSerializer.Deserialize<double[]>(v, (JsonSerializerOptions?)null) ?? new double[5],
                new ValueComparer<double[]>((a, c) => a!.SequenceEqual(c!), v => v.Aggregate(0, (h, d) => HashCode.Combine(h, d)), v => v.ToArray()));
        });

        b.Entity<HeroPair>(e => e.HasKey(x => new { x.MetaSnapshotId, x.HeroA, x.HeroB }));
    }
}
