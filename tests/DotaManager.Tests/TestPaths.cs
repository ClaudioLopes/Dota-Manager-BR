namespace DotaManager.Tests;

internal static class TestPaths
{
    /// <summary>Raiz do repositório (onde está DotaManager.slnx).</summary>
    public static string RepoRoot { get; } = FindRoot();

    public static string Data(string file) => Path.Combine(RepoRoot, "data", file);

    public static string Fixture(string file) => Path.Combine(RepoRoot, "tests", "DotaManager.Tests", "Fixtures", file);

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DotaManager.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada");
    }
}
