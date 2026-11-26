using DotaManager.Domain.Meta;

namespace DotaManager.Application.Meta;

public interface IMetaSnapshotStore
{
    Task<MetaSnapshot?> GetLatestAsync(CancellationToken ct = default);
    Task<MetaSnapshot?> GetAsync(int id, CancellationToken ct = default);
    Task<bool> AnyAsync(CancellationToken ct = default);
    /// <summary>Grava como snapshot novo (nunca sobrescreve: carreiras apontam para o Id antigo).</summary>
    Task<int> AddAsync(MetaSnapshot snapshot, CancellationToken ct = default);
}
