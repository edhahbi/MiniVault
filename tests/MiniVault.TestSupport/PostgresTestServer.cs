using Microsoft.EntityFrameworkCore;

using MiniVault.Coordinator.Infrastructure.Persistence;

using Npgsql;

using Testcontainers.PostgreSql;

namespace MiniVault.TestSupport;

/// <summary>
/// One PostgreSQL container per test process, with a fresh database for each caller. Testcontainers
/// removes the container when the process exits.
/// </summary>
public static class PostgresTestServer
{
    public const string Image = "postgres:18-alpine";

    private static readonly Lazy<Task<PostgreSqlContainer>> Container = new(StartAsync);

    /// <summary>Creates an empty database and returns its connection string.</summary>
    public static async Task<string> CreateDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var container = await Container.Value;
        var name = $"minivault_{Guid.NewGuid():N}";

        await using (var connection = new NpgsqlConnection(container.GetConnectionString()))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = name }.ConnectionString;
    }

    /// <summary>A context factory for a fresh database, migrated to the latest schema.</summary>
    public static async Task<IDbContextFactory<CoordinatorDbContext>> CreateMigratedDatabaseAsync(
        CancellationToken cancellationToken = default)
    {
        var factory = CreateFactory(await CreateDatabaseAsync(cancellationToken));
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
        return factory;
    }

    public static IDbContextFactory<CoordinatorDbContext> CreateFactory(string connectionString) =>
        new Factory(new DbContextOptionsBuilder<CoordinatorDbContext>().UseNpgsql(connectionString).Options);

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        var container = new PostgreSqlBuilder(Image).Build();
        await container.StartAsync();
        return container;
    }

    private sealed class Factory(DbContextOptions<CoordinatorDbContext> options)
        : IDbContextFactory<CoordinatorDbContext>
    {
        public CoordinatorDbContext CreateDbContext() => new(options);
    }
}