using Microsoft.EntityFrameworkCore;
using MiniVault.Coordinator.Application.Auth;

namespace MiniVault.Coordinator.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<CoordinatorDbContext>>();
        await using var db = await factory.CreateDbContextAsync(cancellationToken);

        if (db.Database.GetMigrations().Any())
        {
            await db.Database.MigrateAsync(cancellationToken);
            var logger = scope.ServiceProvider.GetRequiredService<ILogger<CoordinatorDbContext>>();
            CoordinatorLog.MigrationsApplied(logger);
        }
        else
        {
            await db.Database.EnsureCreatedAsync(cancellationToken);
        }

        var seeder = scope.ServiceProvider.GetRequiredService<AdminSeeder>();
        await seeder.SeedAsync(cancellationToken);
    }
}
