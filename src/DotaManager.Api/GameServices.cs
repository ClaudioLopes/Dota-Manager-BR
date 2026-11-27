using System.Collections.Concurrent;
using DotaManager.Application.Career;
using DotaManager.Application.Meta;
using DotaManager.Domain.Career;
using DotaManager.Domain.Meta;
using DotaManager.Infrastructure;
using DotaManager.Meta.Calculation;
using DotaManager.Simulation.Career;
using DotaManager.Simulation.Meta;
using CareerState = DotaManager.Domain.Career.Career;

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

/// <summary>
/// Contexto do jogo: constantes de /data e um contexto por snapshot do meta. Cada carreira usa o snapshot dela e só
/// adota o mais recente na virada de temporada (seção 3.5: patch novo nunca entra no meio de uma série).
/// </summary>
public sealed class GameServices(IServiceScopeFactory scopes, string dataDir, MetaSnapshot latest, CareerContext latestContext)
{
    private readonly ConcurrentDictionary<int, (MetaSnapshot Snapshot, CareerContext Context)> _bySnapshot =
        new() { [latest.Id] = (latest, latestContext) };
    private readonly Dictionary<int, HeroMeta> _heroes = latest.Heroes.ToDictionary(h => h.HeroId);
    private int _latestId = latest.Id;

    /// <summary>Contexto do snapshot mais recente (para carreiras novas e dados gerais).</summary>
    public CareerContext Ctx => _bySnapshot[_latestId].Context;
    public MetaSnapshot Snapshot => _bySnapshot[_latestId].Snapshot;

    public CareerContext ContextFor(CareerState c) => Load(c.MetaSnapshotId == 0 ? _latestId : c.MetaSnapshotId).Context;
    public CareerService ServiceFor(CareerState c) => new(ContextFor(c));

    private (MetaSnapshot Snapshot, CareerContext Context) Load(int snapshotId) =>
        _bySnapshot.GetOrAdd(snapshotId, id =>
        {
            using var scope = scopes.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IMetaSnapshotStore>();
            var snapshot = store.GetAsync(id).GetAwaiter().GetResult() ?? _bySnapshot[_latestId].Snapshot;
            var priors = GameData.LoadPriorsAsync(dataDir, snapshot.Patch).GetAwaiter().GetResult();
            return (snapshot, latestContext.WithMeta(new MetaContext(snapshot, priors)));
        });

    /// <summary>Verifica no banco se o job de sync gravou um snapshot novo.</summary>
    public int RefreshLatest()
    {
        using var scope = scopes.CreateScope();
        var latestNow = scope.ServiceProvider.GetRequiredService<IMetaSnapshotStore>().GetLatestAsync().GetAwaiter().GetResult();
        if (latestNow is not null && latestNow.Id != _latestId)
        {
            Load(latestNow.Id);
            _latestId = latestNow.Id;
        }
        return _latestId;
    }

    /// <summary>
    /// Na virada de temporada, a carreira passa para o snapshot mais recente. Patch novo: notícia com quem subiu e
    /// quem caiu (seção 3.5, item 5) e familiaridade com o meta de volta a 40 (seção 5.4).
    /// </summary>
    public void ApplyLatestMeta(CareerState c)
    {
        var latestId = RefreshLatest();
        if (c.MetaSnapshotId == latestId) return;
        var old = Load(c.MetaSnapshotId == 0 ? latestId : c.MetaSnapshotId).Snapshot;
        var now = Load(latestId);
        c.MetaSnapshotId = latestId;
        if (old.Patch == now.Snapshot.Patch)
        {
            c.Message(InboxKind.Patch, $"Meta do patch {now.Snapshot.Patch} atualizado", "Novos números do cenário pro entram nesta temporada.");
            return;
        }
        c.MetaPatch = now.Snapshot.Patch;
        foreach (var t in c.Teams.Values) t.MetaFamiliarity = now.Context.Config.Training.FamiliarityOnPatch;
        var report = PatchReport.Compare(old, now.Snapshot);
        var roster = c.HumanTeam.Roster.Where(c.Players.ContainsKey).Select(id => c.Players[id])
            .Select(p => (p.Nick, p.HeroPool.OrderByDescending(h => h.IsSignature).ThenByDescending(h => h.Mastery).Take(3)
                .Select(h => (h.HeroId, h.IsSignature))));
        var impact = report.RosterImpact(roster);
        var body = report.Body() + (impact.Count > 0
            ? "\nSeu elenco:\n" + string.Join("\n", impact)
            : "\nSeu elenco: nenhum herói principal mudou muito.");
        c.Message(InboxKind.Patch, report.Headline(),
            body + $"\nA familiaridade com o meta de todos os times voltou a {now.Context.Config.Training.FamiliarityOnPatch:0}.");
    }

    public HeroMeta? Hero(int heroId) => _heroes.GetValueOrDefault(heroId);
    public string HeroName(int heroId) => _heroes.TryGetValue(heroId, out var h) ? h.Name : $"#{heroId}";
    public string HeroIcon(int heroId) => _heroes.TryGetValue(heroId, out var h) ? h.IconUrl : "";
    public string HeroImage(int heroId) => _heroes.TryGetValue(heroId, out var h) ? h.ImgUrl : "";
}
