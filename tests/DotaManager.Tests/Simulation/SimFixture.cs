using DotaManager.Domain.Calibration;
using DotaManager.Domain.Draft;
using DotaManager.Meta;
using DotaManager.Meta.RealData;
using DotaManager.Simulation.Calibration;
using DotaManager.Simulation.Config;
using DotaManager.Simulation.Meta;
using DotaManager.Simulation.Players;

namespace DotaManager.Tests.Simulation;

/// <summary>Carrega os arquivos de /data uma vez para todos os testes do motor.</summary>
public sealed class SimFixture
{
    public MetaContext Meta { get; }
    public BalanceConfig Balance { get; }
    public IReadOnlyList<DraftStep> Order { get; }
    public ArchetypeFile Archetypes { get; }
    public NameData Names { get; }
    public PositionWeights Weights { get; }
    public CalibrationTargets Targets { get; }
    public SimHarness Harness { get; }

    public SimFixture()
    {
        var snapshot = MetaSnapshotJson.LoadAsync(TestPaths.Data("seed-meta.json")).GetAwaiter().GetResult();
        var priorsPath = TestPaths.Data($"draft-priors-{snapshot.Patch}.json");
        var priors = File.Exists(priorsPath) ? RealDataFiles.LoadAsync<DraftPriors>(priorsPath).GetAwaiter().GetResult() : null;
        Meta = new MetaContext(snapshot, priors);
        Balance = BalanceConfig.FromJson(File.ReadAllText(TestPaths.Data("balance.json")));
        Order = RealDataFiles.LoadDraftOrderAsync(TestPaths.Data("draft-order.json")).GetAwaiter().GetResult();
        Archetypes = ArchetypeFile.FromJson(File.ReadAllText(TestPaths.Data("archetypes.json")));
        Names = NameData.FromJson(File.ReadAllText(TestPaths.Data("names.json")));
        Weights = PositionWeights.FromJson(File.ReadAllText(TestPaths.Data("position-weights.json")));
        Targets = RealDataFiles.LoadAsync<CalibrationTargets>(TestPaths.Data("calibration-targets.json")).GetAwaiter().GetResult();
        Harness = new SimHarness(Meta, Balance, Order);
    }

    public PlayerGenerator Generator(params string[] reservedNicks) =>
        new(Meta, Archetypes, Names, reservedNicks.Select(PlayerGenerator.NickHash).ToHashSet());
}

[CollectionDefinition("sim")]
public sealed class SimCollection : ICollectionFixture<SimFixture>;
