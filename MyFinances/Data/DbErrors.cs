using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MyFinances.Data
{
    public static class DbErrors
    {
        /// <summary>A unique index turned the save away (SQL Server 2601 or 2627).</summary>
        public static bool IsDuplicateKey(Exception ex) =>
            ex is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } };
    }
}
