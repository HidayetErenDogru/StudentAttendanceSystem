using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Data
{
    /// <summary>
    /// Backups of the whole database and restoring them. A backup is a copy made with SQLite's
    /// online backup API, encrypted with the database's key like the database itself, and checked
    /// after writing. Restoring first backs up the current database, then replaces it in one step.
    /// </summary>
    public static class DatabaseBackup
    {
        public const string Extension = ".backup";
        private const string TimeFormat = "yyyyMMdd-HHmmss";
        private const string AutomaticSuffix = "-auto";
        private const string BeforeRestoreSuffix = "-before-restore";

        /// <summary>Tables every database of this application has, from the first version on.</summary>
        private static readonly string[] RequiredTables = { "Students", "Courses", "Attendance" };

        /// <summary>The backup folder (created if needed): <c>Data\Backups</c> next to the database.</summary>
        public static string Folder()
        {
            string folder = Database.GetBackupFolder();
            Directory.CreateDirectory(folder);
            return folder;
        }

        /// <summary>Default name: <c>attendance-20261211-153000.backup</c> (UTC), with -auto or -before-restore.</summary>
        public static string DefaultFileName(BackupKind kind, DateTime utc) =>
            "attendance-" + utc.ToString(TimeFormat, CultureInfo.InvariantCulture) + kind switch
            {
                BackupKind.Automatic => AutomaticSuffix,
                BackupKind.BeforeRestore => BeforeRestoreSuffix,
                _ => ""
            } + Extension;

        // ---- creating -------------------------------------------------------------------------------

        /// <summary>
        /// Backs up the database to <paramref name="destination"/> (default: the backup folder). The
        /// copy is written to a temporary file, checked (integrity and the row count of every table)
        /// and only then moved to its name; an existing file of that name is replaced. Only a name ending
        /// in <c>.backup</c> is accepted, so a chosen file can never replace the key file, the
        /// preferences or any other file.
        /// </summary>
        public static BackupInfo Create(BackupKind kind, DateTime nowUtc, string? destination = null)
        {
            nowUtc = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            destination = Path.GetFullPath(destination ?? UniquePath(Folder(), DefaultFileName(kind, nowUtc)));
            if (string.Equals(destination, Path.GetFullPath(Database.GetDatabasePath()), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A backup can not replace the database itself.");
            if (!destination.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"A backup file name must end in {Extension}, so that it can not replace another file.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? ".");

            string temp = destination + ".writing";
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
                Dictionary<string, long> expected;
                using (var source = Database.GetConnection())
                {
                    source.Open();
                    expected = DatabaseEncryption.RowCounts(source);
                    using (var target = new SqliteConnection(Database.ConnectionStringFor(temp)))
                    {
                        target.Open();
                        source.BackupDatabase(target);
                    }
                }

                var (info, _) = Check(temp, Database.CurrentKeyForBackups(), kind, nowUtc);
                if (!expected.OrderBy(p => p.Key).SequenceEqual(info.RowCounts.OrderBy(p => p.Key)))
                    throw new InvalidOperationException("The backup does not hold the same rows as the database.");

                File.Move(temp, destination, overwrite: true);
                File.SetLastWriteTimeUtc(destination, nowUtc);
                return info with { Path = destination };
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        /// <summary>A name not in use yet: a generated name never replaces an existing backup (it may be the one being restored).</summary>
        private static string UniquePath(string folder, string fileName)
        {
            string path = Path.Combine(folder, fileName);
            for (int n = 2; File.Exists(path); n++)
                path = Path.Combine(folder, Path.GetFileNameWithoutExtension(fileName) + $"-{n}" + Extension);
            return path;
        }

        /// <summary>
        /// Makes the daily automatic backup if the newest one is older than <paramref name="interval"/>,
        /// and keeps only the newest <paramref name="keep"/> automatic backups. Null when none was due.
        /// </summary>
        public static BackupInfo? CreateAutomaticIfDue(DateTime nowUtc, TimeSpan interval, int keep)
        {
            var automatic = AutomaticBackups();
            if (automatic.Count > 0 && nowUtc - automatic.Max(a => a.CreatedUtc) < interval)
                return null;

            var created = Create(BackupKind.Automatic, nowUtc);
            foreach (var old in AutomaticBackups().OrderByDescending(a => a.CreatedUtc).Skip(keep))
                File.Delete(old.Path);
            return created;
        }

        private static List<(string Path, DateTime CreatedUtc)> AutomaticBackups() =>
            Directory.GetFiles(Folder(), "*" + Extension).Where(p => KindOf(p) == BackupKind.Automatic)
                .Select(p => (Path: p, CreatedUtc: CreatedUtc(p)))
                .ToList();

        // ---- checking -------------------------------------------------------------------------------

        /// <summary>The backups in the backup folder, newest first, each checked.</summary>
        public static BackupListing List()
        {
            string folder = Folder();
            var good = new List<BackupInfo>();
            var bad = new List<UnusableBackup>();
            foreach (string file in Directory.GetFiles(folder, "*" + Extension))
            {
                try { good.Add(Inspect(file)); }
                catch (BackupException ex) { bad.Add(new UnusableBackup(file, ex.Problem, ex.Message)); }
            }
            return new BackupListing(folder,
                good.OrderByDescending(b => b.CreatedUtc).ToList(),
                bad.OrderBy(b => b.FileName, StringComparer.OrdinalIgnoreCase).ToList());
        }

        /// <summary>
        /// Checks a backup file: it must open (with this database's key, the recovery key given, or
        /// without a key if it is an unencrypted copy made by an earlier version), pass the integrity
        /// check, be a database of this application and not come from a newer version.
        /// </summary>
        /// <exception cref="BackupException">The file can not be restored.</exception>
        public static BackupInfo Inspect(string path, string? recoveryKey = null) => Open(path, recoveryKey).Info;

        private static (BackupInfo Info, byte[]? Key) Open(string path, string? recoveryKey)
        {
            if (!File.Exists(path))
                throw new BackupException(BackupProblem.NotFound, L.T("The backup file does not exist."));

            var state = DatabaseEncryption.Probe(path);
            if (state == DatabaseFileState.Empty)
                throw new BackupException(BackupProblem.Damaged, L.T("The file is empty."));
            if (state == DatabaseFileState.Encrypted && !LooksLikePages(path))
                throw new BackupException(BackupProblem.Damaged, L.T("The file is not a database backup."));
            if (state == DatabaseFileState.Plaintext)
                return Check(path, null, KindOf(path), CreatedUtc(path));

            byte[]? key;
            if (!string.IsNullOrWhiteSpace(recoveryKey))
            {
                key = DatabaseKey.TryParseRecoveryKey(recoveryKey)
                      ?? throw new BackupException(BackupProblem.WrongRecoveryKey, L.T("This is not a valid recovery key. Check each group of five characters."));
                if (!OpensWith(path, key))
                    throw new BackupException(BackupProblem.WrongRecoveryKey, L.T("This recovery key does not open the backup."));
            }
            else
            {
                key = Database.CurrentKeyForBackups();
                if (!OpensWith(path, key))
                    throw new BackupException(BackupProblem.NeedsRecoveryKey,
                        "The backup was encrypted with the key of another database (another computer or installation), " +
                        "or the file is damaged. Enter the recovery key of that database to restore it.");
            }
            return Check(path, key, KindOf(path), CreatedUtc(path));
        }

        /// <summary>A database file is a whole number of pages (at least 512 bytes each); other files rarely are.</summary>
        private static bool LooksLikePages(string path)
        {
            long length = new FileInfo(path).Length;
            return length >= 512 && length % 512 == 0;
        }

        private static bool OpensWith(string path, byte[] key)
        {
            try { return DatabaseEncryption.KeyOpens(path, key); }
            catch (SqliteException) { return false; }
        }

        private static (BackupInfo, byte[]?) Check(string path, byte[]? key, BackupKind kind, DateTime createdUtc)
        {
            try
            {
                using var conn = new SqliteConnection(DatabaseEncryption.ConnectionString(path, key, foreignKeys: false) + ";Mode=ReadOnly");
                conn.Open();
                using (var check = new SqliteCommand("PRAGMA integrity_check;", conn))
                    if (check.ExecuteScalar() as string != "ok")
                        throw new BackupException(BackupProblem.Damaged, L.T("The backup is damaged: it failed SQLite's integrity check."));

                var counts = DatabaseEncryption.RowCounts(conn);
                if (RequiredTables.Any(t => !counts.ContainsKey(t)))
                    throw new BackupException(BackupProblem.NotThisApplication, L.T("The file is a database, but not a backup of this application."));

                int version;
                using (var cmd = new SqliteCommand("PRAGMA user_version;", conn))
                    version = (int)cmd.ScalarInt64();
                if (version > Migrations.All.Count)
                    throw new BackupException(BackupProblem.NewerVersion,
                        L.F("The backup was made by a newer version of the application (database version {0}). Update the application first.", version));

                var info = new BackupInfo(path, kind, createdUtc, new FileInfo(path).Length, version, key != null, counts);
                return (info, key);
            }
            catch (SqliteException ex)
            {
                throw new BackupException(BackupProblem.Damaged, L.F("The file can not be read as a database: {0}", ex.Message), ex);
            }
        }

        private static string Differences(IReadOnlyDictionary<string, long> expected, IReadOnlyDictionary<string, long> actual) =>
            string.Join(", ", expected.Keys.Union(actual.Keys).OrderBy(k => k, StringComparer.Ordinal)
                .Where(k => expected.GetValueOrDefault(k, -1) != actual.GetValueOrDefault(k, -1))
                .Select(k => $"{k} {expected.GetValueOrDefault(k, -1)} -> {actual.GetValueOrDefault(k, -1)}"));

        private static BackupKind KindOf(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            return name.Contains(AutomaticSuffix + "-", StringComparison.OrdinalIgnoreCase) || name.EndsWith(AutomaticSuffix, StringComparison.OrdinalIgnoreCase) ? BackupKind.Automatic
                 : name.Contains(BeforeRestoreSuffix, StringComparison.OrdinalIgnoreCase) ? BackupKind.BeforeRestore
                 : BackupKind.Manual;
        }

        /// <summary>From the default file name if it has one, otherwise the file's time.</summary>
        private static DateTime CreatedUtc(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.StartsWith("attendance-", StringComparison.OrdinalIgnoreCase) && name.Length >= 11 + TimeFormat.Length &&
                DateTime.TryParseExact(name.Substring(11, TimeFormat.Length), TimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
                return DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            return File.GetLastWriteTimeUtc(path);
        }

        // ---- restoring ------------------------------------------------------------------------------

        /// <summary>
        /// Replaces the database with a backup. Steps: the backup is checked; the current database is
        /// backed up (<c>-before-restore</c>); the backup is copied to a temporary file with this
        /// database's key and checked again; the temporary file replaces the database in one step;
        /// a backup of an older version is then upgraded. If a step before the replacement fails,
        /// the database is unchanged.
        /// </summary>
        public static RestoreReport Restore(string path, DateTime nowUtc, string? recoveryKey = null)
        {
            var (info, sourceKey) = Open(Path.GetFullPath(path), recoveryKey);
            string dbPath = Database.GetDatabasePath();
            if (string.Equals(info.Path, Path.GetFullPath(dbPath), StringComparison.OrdinalIgnoreCase))
                throw new BackupException(BackupProblem.NotThisApplication, L.T("The database can not be restored from itself."));

            var safety = Create(BackupKind.BeforeRestore, nowUtc);

            string temp = dbPath + ".restoring";
            string? plainCopy = null;
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
                byte[] key = Database.CurrentKeyForBackups();
                string source = info.Path;
                if (sourceKey == null)
                {
                    // The backup API copies between encrypted files only: encrypt a copy first.
                    plainCopy = dbPath + ".restoring-plain";
                    File.Copy(info.Path, plainCopy, overwrite: true);
                    DatabaseEncryption.EncryptFile(plainCopy, key);
                    source = plainCopy;
                    sourceKey = key;
                }

                using (var from = new SqliteConnection(DatabaseEncryption.ConnectionString(source, sourceKey, foreignKeys: false)))
                using (var to = new SqliteConnection(DatabaseEncryption.ConnectionString(temp, key, foreignKeys: false)))
                {
                    from.Open();
                    to.Open();
                    from.BackupDatabase(to);
                }

                var (copy, _) = Check(temp, key, info.Kind, info.CreatedUtc);
                if (!info.RowCounts.OrderBy(p => p.Key).SequenceEqual(copy.RowCounts.OrderBy(p => p.Key)))
                    throw new InvalidOperationException("The restored copy does not hold the same rows as the backup: " + Differences(info.RowCounts, copy.RowCounts));

                SqliteConnection.ClearAllPools();
                File.Move(temp, dbPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                if (plainCopy != null && File.Exists(plainCopy)) File.Delete(plainCopy);
            }

            var report = Database.InitializeDatabase(seedDemoData: false);
            return new RestoreReport(info, safety, report.FromVersion, report.ToVersion);
        }
    }
}
