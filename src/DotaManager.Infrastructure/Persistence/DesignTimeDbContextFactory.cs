using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DotaManager.Infrastructure.Persistence;

/// <summary>Usada só pelo "dotnet ef migrations add": cria o contexto sem subir a Api.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<DotaManagerDbContext>
{
    public DotaManagerDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<DotaManagerDbContext>().UseSqlite("Data Source=design.db").Options);
}
