using CareerState = DotaManager.Domain.Career.Career;

namespace DotaManager.Application.Career;

public sealed record CareerSummary(int Id, string Name, string TeamName, string Region, int Season, int Week, DateTimeOffset UpdatedAt);

/// <summary>
/// Onde as carreiras ficam salvas. Cada carreira pertence a uma chave de dono (gerada pelo navegador): quem não tem
/// a chave não vê nem altera a carreira. Toda alteração passa por <see cref="UseAsync"/>, uma de cada vez por carreira.
/// </summary>
public interface ICareerStore
{
    Task<int> CreateAsync(CareerState career, string name, string ownerKey, CancellationToken ct = default);
    Task<IReadOnlyList<CareerSummary>> ListAsync(string ownerKey, CancellationToken ct = default);

    /// <summary>
    /// Carrega a carreira do dono, executa a ação com exclusividade e salva se <paramref name="save"/>.
    /// Lança <see cref="KeyNotFoundException"/> se a carreira não existe ou é de outro dono.
    /// </summary>
    Task<T> UseAsync<T>(int id, string ownerKey, Func<CareerState, T> action, bool save, CancellationToken ct = default);

    /// <summary>Passa todas as carreiras de um dono para outro (chave do navegador → conta). Retorna quantas.</summary>
    Task<int> ReassignAsync(string fromOwner, string toOwner, CancellationToken ct = default);

    /// <summary>Apaga a carreira do dono. False se não existe ou é de outro dono.</summary>
    Task<bool> DeleteAsync(int id, string ownerKey, CancellationToken ct = default);
}
