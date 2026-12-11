using System;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace StudentAttendanceSystem.Data
{
    /// <summary>Small helpers that Microsoft.Data.Sqlite does not provide directly.</summary>
    public static class SqliteHelpers
    {
        /// <summary>SQLITE_CONSTRAINT: a UNIQUE, NOT NULL, CHECK or FOREIGN KEY rule was broken.</summary>
        public const int ConstraintError = 19;

        /// <summary>The rowid of the last row inserted on this connection.</summary>
        public static long LastInsertRowId(this SqliteConnection conn, SqliteTransaction? tx = null)
        {
            using var cmd = new SqliteCommand("SELECT last_insert_rowid();", conn, tx);
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        /// <summary>The single value of a query as a number (COUNT, MAX, PRAGMA ...); 0 for NULL.</summary>
        public static long ScalarInt64(this SqliteCommand cmd) =>
            cmd.ExecuteScalar() is object value and not DBNull ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : 0;

        /// <summary>True if a constraint failed and the message names the column, e.g. "Users.UserName".</summary>
        public static bool IsConstraint(this SqliteException ex, string column) =>
            ex.SqliteErrorCode == ConstraintError && ex.Message.Contains(column, StringComparison.OrdinalIgnoreCase);
    }
}
