using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Infrastructure;

/// <summary>
/// Classifies database constraint failures so endpoints can answer them as
/// conflicts instead of surfacing a 500. Business invariants (unique slugs,
/// reference integrity) are enforced by the database, so hitting these under
/// concurrency is normal operation, not a bug.
/// </summary>
public static class PostgresErrors
{
    public static bool IsUniqueViolation(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public static bool IsForeignKeyViolation(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };

    public static bool IsCheckViolation(this DbUpdateException exception, string constraintName) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.CheckViolation,
            ConstraintName: var actualConstraint,
        }
        && actualConstraint == constraintName;
}
