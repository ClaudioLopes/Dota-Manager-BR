using DotaManager.Application.Meta;
using DotaManager.Domain.Meta;
using DotaManager.Meta.Calculation;
using Microsoft.EntityFrameworkCore;

namespace DotaManager.Infrastructure.Persistence;

public sealed class EfMetaSnapshotStore(DotaManagerDbContext db) : IMetaSnapshotStore
{
    public async Task<MetaSnapshot?> GetLatestAsync(CancellationToken ct = default)
    {
        var id = await db.MetaSnapshots.OrderByDescending(s => s.Id).Select(s => (int?)s.Id).FirstOrDefaultAsync(ct);
        return id is null ? null : await GetAsync(id.Value, ct);
    }

    public Task<MetaSnapshot?> GetAsync(int id, CancellationToken ct = default) =>
        db.MetaSnapshots.AsNoTracking().AsSplitQuery()
            .Include(s => s.Heroes).Include(s => s.Pairs)
            .FirstOrDefaultAsync(s => s.Id == id, ct);

    public Task<bool> AnyAsync(CancellationToken ct = default) => db.MetaSnapshots.AnyAsync(ct);

    public async Task<int> AddAsync(MetaSnapshot snapshot, CancellationToken ct = default)
    {
        var copy = SnapshotBlender.Clone(snapshot); // Id = 0, sem chaves herdadas
        db.MetaSnapshots.Add(copy);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return copy.Id;
    }
}
