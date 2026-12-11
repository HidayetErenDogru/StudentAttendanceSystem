using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using System.Globalization;
using System.IO;
using System.Linq;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Data
{
    /// <summary>One schema change. <see cref="Apply"/> runs inside a transaction and may return a note for the report.</summary>
    public sealed record Migration(int Version, string Description, Func<SqliteConnection, SqliteTransaction, string?> Apply);

    /// <summary>What <see cref="SchemaMigrator.Migrate"/> did.</summary>
    public sealed record MigrationReport(int FromVersion, int ToVersion, string? BackupPath, IReadOnlyList<string> Notes)
    {
        public bool Upgraded => ToVersion > FromVersion;

        /// <summary>The file was unencrypted (left by an earlier version) and has been encrypted.</summary>
        public bool EncryptedExistingDatabase { get; init; }

        /// <summary>Unencrypted backups next to the database that have been encrypted.</summary>
        public int EncryptedBackups { get; init; }
    }

    /// <summary>Thrown when the database file was written by a newer version of the application.</summary>
    public sealed class DatabaseVersionException : Exception
    {
        public DatabaseVersionException(int fileVersion, int supportedVersion)
            : base(L.F("This database uses schema version {0}, but this version of the application supports up to version {1}. Please use a newer version of the application.",
                fileVersion, supportedVersion))
        {
            FileVersion = fileVersion;
            SupportedVersion = supportedVersion;
        }

        public int FileVersion { get; }
        public int SupportedVersion { get; }
    }

    /// <summary>
    /// Brings a database up to the latest schema version. The version is stored in SQLite's
    /// <c>PRAGMA user_version</c> (0 = the original schema). Each migration runs in its own
    /// transaction together with the version update, so a failure leaves the database at the
    /// last completed version. An existing file is backed up before the first change.
    /// </summary>
    public sealed class SchemaMigrator
    {
        private readonly IReadOnlyList<Migration> _migrations;

        public SchemaMigrator(IReadOnlyList<Migration> migrations)
        {
            for (int i = 0; i < migrations.Count; i++)
            {
                if (migrations[i].Version != i + 1)
                    throw new ArgumentException("Migrations must be numbered 1, 2, 3, ... without gaps.", nameof(migrations));
            }
            _migrations = migrations;
        }

        public int LatestVersion => _migrations.Count;

        public static int GetVersion(SqliteConnection conn)
        {
            using var cmd = new SqliteCommand("PRAGMA user_version;", conn);
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        /// <param name="conn">Open connection to the database.</param>
        /// <param name="databasePath">File path, used to place the backup next to it.</param>
        /// <param name="backupBeforeUpgrade">False for a brand-new file that holds no data yet.</param>
        public MigrationReport Migrate(SqliteConnection conn, string databasePath, bool backupBeforeUpgrade)
        {
            int from = GetVersion(conn);
            if (from > LatestVersion)
                throw new DatabaseVersionException(from, LatestVersion);

            var notes = new List<string>();
            if (from == LatestVersion)
                return new MigrationReport(from, from, null, notes);

            string? backupPath = backupBeforeUpgrade ? Backup(conn, databasePath, from) : null;

            foreach (var migration in _migrations.Where(m => m.Version > from))
            {
                using var tx = conn.BeginTransaction();
                try
                {
                    string? note = migration.Apply(conn, tx);
                    if (!string.IsNullOrWhiteSpace(note)) notes.Add($"v{migration.Version}: {note}");

                    // PRAGMA does not accept parameters; the value is an int we control.
                    using (var cmd = new SqliteCommand($"PRAGMA user_version = {migration.Version};", conn, tx))
                        cmd.ExecuteNonQuery();

                    tx.Commit();
                }
                catch
                {
                    tx.Rollback();
                    throw;
                }
            }

            return new MigrationReport(from, LatestVersion, backupPath, notes);
        }

        /// <summary>
        /// Copies the database with SQLite's online backup API (consistent even while open). The copy
        /// uses the connection's own settings, so an encrypted database gives an encrypted backup.
        /// </summary>
        private static string Backup(SqliteConnection conn, string databasePath, int version)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? ".";
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string backupPath = Path.Combine(folder, $"{Path.GetFileName(databasePath)}.v{version}-{stamp}.bak");

            var settings = new SqliteConnectionStringBuilder(conn.ConnectionString) { DataSource = backupPath };
            using var target = new SqliteConnection(settings.ToString());
            target.Open();
            conn.BackupDatabase(target);
            return backupPath;
        }
    }
}
