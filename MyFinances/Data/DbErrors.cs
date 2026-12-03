using Npgsql;
using Microsoft.EntityFrameworkCore;

namespace MyFinances.Data
{
    public static class DbErrors
    {
        /// <summary>A unique index turned the save away (PostgreSQL 23505).</summary>
        public static bool IsDuplicateKey(Exception ex) =>
            ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } };
    }
}
