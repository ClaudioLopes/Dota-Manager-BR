using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Application.Career;

public sealed record CareerSummary(int Id, string Name, string TeamName, string Region, int Season, int Week, DateTimeOffset UpdatedAt);

/// <summary>Onde as carreiras ficam salvas. Toda alteração passa por <see cref="UseAsync"/>, uma de cada vez por carreira.</summary>
public interface ICareerStore
{
    Task<int> CreateAsync(CareerState career, string name, CancellationToken ct = default);
    Task<IReadOnlyList<CareerSummary>> ListAsync(CancellationToken ct = default);
    Task<bool> ExistsAsync(int id, CancellationToken ct = default);

    /// <summary>Carrega a carreira, executa a ação com exclusividade e salva se <paramref name="save"/>.</summary>
    Task<T> UseAsync<T>(int id, Func<CareerState, T> action, bool save, CancellationToken ct = default);
}
