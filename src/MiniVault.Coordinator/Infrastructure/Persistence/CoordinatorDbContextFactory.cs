using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MiniVault.Coordinator.Infrastructure.Persistence;

public sealed class CoordinatorDbContextFactory : IDesignTimeDbContextFactory<CoordinatorDbContext>
{
    public CoordinatorDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Data Source=minivault.db";

        var options = new DbContextOptionsBuilder<CoordinatorDbContext>()
            .UseSqlite(connectionString)
            .Options;

        return new CoordinatorDbContext(options);
    }
}
