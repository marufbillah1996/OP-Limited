using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FeeLedger.Api.Infrastructure.Persistence;

public static class DbErrors
{
    /// <summary>True when the save failed on the given unique index.</summary>
    public static bool IsUniqueViolation(this DbUpdateException exception, string constraintName) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres
        && string.Equals(postgres.ConstraintName, constraintName, StringComparison.Ordinal);

    public static bool IsUniqueViolation(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>True when a sequence ran past its maximum (used for the 3-digit branch code).</summary>
    public static bool IsSequenceExhausted(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: "2200H" };
}
