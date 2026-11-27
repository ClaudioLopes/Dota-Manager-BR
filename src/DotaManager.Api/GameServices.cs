using DotaManager.Application.Career;
using DotaManager.Domain.Meta;
using DotaManager.Simulation.Career;

namespace DotaManager.Api;

/// <summary>Preenchido na subida, depois que o banco e o seed do meta estão prontos (o DI é montado antes disso).</summary>
public sealed class GameServicesHolder
{
    private GameServices? _game;
    public GameServices Game
    {
        get => _game ?? throw new InvalidOperationException("Jogo ainda não carregado.");
        set => _game = value;
    }
}

/// <summary>Contexto do jogo carregado uma vez na subida: meta vigente, constantes e o serviço de carreira.</summary>
public sealed class GameServices(CareerContext ctx, MetaSnapshot snapshot)
{
    public CareerContext Ctx { get; } = ctx;
    public CareerService Careers { get; } = new(ctx);
    public MetaSnapshot Snapshot { get; } = snapshot;
    private readonly Dictionary<int, HeroMeta> _heroes = snapshot.Heroes.ToDictionary(h => h.HeroId);

    public HeroMeta? Hero(int heroId) => _heroes.GetValueOrDefault(heroId);
    public string HeroName(int heroId) => _heroes.TryGetValue(heroId, out var h) ? h.Name : $"#{heroId}";
    public string HeroIcon(int heroId) => _heroes.TryGetValue(heroId, out var h) ? h.IconUrl : "";
}
