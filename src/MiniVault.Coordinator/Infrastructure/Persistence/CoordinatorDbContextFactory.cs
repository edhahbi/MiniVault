using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MiniVault.Coordinator.Infrastructure.Persistence;

public sealed class CoordinatorDbContextFactory : IDesignTimeDbContextFactory<CoordinatorDbContext>
{
    public CoordinatorDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Database=minivault;Username=minivault";

        var options = new DbContextOptionsBuilder<CoordinatorDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new CoordinatorDbContext(options);
    }
}