using System.Collections.Generic;
using System.Data.SQLite;

namespace StudentAttendanceSystem.Data
{
    /// <summary>
    /// The application's schema history. Version 0 is the original schema created by
    /// <see cref="Database.InitializeDatabase"/>. Never edit a released migration; add a new one.
    /// </summary>
    public static class Migrations
    {
        public static IReadOnlyList<Migration> All { get; } = new List<Migration>();

        /// <summary>Runs one SQL statement inside a migration's transaction.</summary>
        public static int Execute(SQLiteConnection conn, SQLiteTransaction tx, string sql)
        {
            using var cmd = new SQLiteCommand(sql, conn, tx);
            return cmd.ExecuteNonQuery();
        }
    }
}
