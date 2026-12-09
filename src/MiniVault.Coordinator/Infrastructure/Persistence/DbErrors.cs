using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace MiniVault.Coordinator.Infrastructure.Persistence;

public static class DbErrors
{
    /// <summary>True when the save failed because it would break the named unique index.</summary>
    public static bool IsUniqueViolation(DbUpdateException exception, string indexName) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        } postgres
        && string.Equals(postgres.ConstraintName, indexName, StringComparison.Ordinal);
}