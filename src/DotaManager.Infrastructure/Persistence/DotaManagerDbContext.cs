using System.Text.Json;
using DotaManager.Domain.Meta;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace DotaManager.Infrastructure.Persistence;

/// <summary>Meta, carreiras e contas (ASP.NET Core Identity, e-mail e senha: DESIGN.md 9.4).</summary>
public sealed class DotaManagerDbContext(DbContextOptions<DotaManagerDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<MetaSnapshot> MetaSnapshots => Set<MetaSnapshot>();
    public DbSet<HeroMeta> HeroMetas => Set<HeroMeta>();
    public DbSet<HeroPair> HeroPairs => Set<HeroPair>();
    public DbSet<CareerRecord> Careers => Set<CareerRecord>();

    /// <summary>
    /// Aplica as migrations. Um banco antigo criado por EnsureCreated (Fases 1–4, sem histórico de migrations) é
    /// copiado para *.legacy-AAAAMMDD.db e recriado: o meta volta do seed e o esquema passa a ser versionado.
    /// Retorna o caminho da cópia, se houve.
    /// </summary>
    public async Task<string?> MigrateAsync(CancellationToken ct = default)
    {
        string? backup = null;
        var conn = Database.GetDbConnection();
        // Só fecha se fui eu que abri: fechar uma conexão em memória que já vinha aberta apaga o banco.
        var openedHere = conn.State != System.Data.ConnectionState.Open;
        if (openedHere) await conn.OpenAsync(ct);
        int Count(string table)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT count(*) FROM sqlite_master WHERE type='table' AND name='{table}'";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        var legacy = Count("MetaSnapshots") > 0 && Count("__EFMigrationsHistory") == 0;
        var file = conn.DataSource;
        if (openedHere) await conn.CloseAsync();

        if (legacy && !string.IsNullOrEmpty(file) && File.Exists(file))
        {
            backup = Path.ChangeExtension(file, $".legacy-{DateTime.UtcNow:yyyyMMddHHmmss}.db");
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Copy(file, backup);
            await Database.EnsureDeletedAsync(ct);
        }
        await Database.MigrateAsync(ct);
        return backup;
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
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

        b.Entity<CareerRecord>(e =>
        {
            e.ToTable("Careers");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.OwnerKey);
            e.Property(x => x.OwnerKey).HasMaxLength(64);
            e.Property(x => x.CreatedAt).HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
            e.Property(x => x.UpdatedAt).HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
        });
    }
}
