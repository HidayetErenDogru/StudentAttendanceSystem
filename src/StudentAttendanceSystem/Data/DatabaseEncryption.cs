using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Data
{
    /// <summary>What a database file is, judged from its first bytes.</summary>
    public enum DatabaseFileState
    {
        NotFound,
        Empty,
        /// <summary>An ordinary SQLite file: anyone can read it.</summary>
        Plaintext,
        /// <summary>Not readable without the key (SQLite3 Multiple Ciphers, ChaCha20-Poly1305).</summary>
        Encrypted
    }

    /// <summary>The database can not be opened because its key is missing, unreadable or wrong.</summary>
    public sealed class DatabaseLockedException : Exception
    {
        public DatabaseLockedException(KeyProblem problem) : base(MessageFor(problem)) => Problem = problem;

        public KeyProblem Problem { get; }

        private static string MessageFor(KeyProblem problem) => problem switch
        {
            KeyProblem.Missing => L.T("The database is encrypted, but its key file (attendance.db.key) is missing."),
            KeyProblem.Unreadable => L.T("The database key can not be read on this computer. This happens when the database was moved from another computer or Windows was reinstalled."),
            _ => L.T("The stored key does not open this database. The database file may have been replaced.")
        };
    }

    /// <summary>File-level work: recognising, encrypting and checking database files.</summary>
    public static class DatabaseEncryption
    {
        private static readonly byte[] PlainHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");

        /// <summary>SQLITE_NOTADB: the file is encrypted with another key, or not a database.</summary>
        public const int NotADatabaseError = 26;

        public static DatabaseFileState Probe(string path)
        {
            if (!File.Exists(path)) return DatabaseFileState.NotFound;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length == 0) return DatabaseFileState.Empty;
            var head = new byte[PlainHeader.Length];
            int read = stream.Read(head, 0, head.Length);
            return read == head.Length && head.AsSpan().SequenceEqual(PlainHeader)
                ? DatabaseFileState.Plaintext
                : DatabaseFileState.Encrypted;
        }

        /// <summary>Connection string for a file; with a key, the file is read and written encrypted.</summary>
        public static string ConnectionString(string path, byte[]? key, bool foreignKeys = true) => new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = foreignKeys,
            Pooling = false,
            Password = key == null ? null : DatabaseKey.ToSqlitePassword(key)
        }.ToString();

        /// <summary>True if the key opens the file; false if SQLite reports it is not a database with this key.</summary>
        public static bool KeyOpens(string path, byte[] key)
        {
            try
            {
                using var conn = new SqliteConnection(ConnectionString(path, key, foreignKeys: false));
                conn.Open();
                using var cmd = new SqliteCommand("SELECT COUNT(*) FROM sqlite_master;", conn);
                cmd.ExecuteScalar();
                return true;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == NotADatabaseError)
            {
                return false;
            }
        }

        /// <summary>
        /// Encrypts a plaintext database file in place, safely: the file is copied, the copy is
        /// encrypted (PRAGMA rekey) and checked (integrity check and the row count of every table),
        /// and only then does it replace the original. If anything fails, the original is untouched.
        /// </summary>
        public static void EncryptFile(string path, byte[] key)
        {
            if (Probe(path) != DatabaseFileState.Plaintext)
                throw new InvalidOperationException("Only an unencrypted database file can be encrypted.");

            string temp = path + ".encrypting";
            if (File.Exists(temp)) File.Delete(temp);

            // Opening the original first rolls back an interrupted transaction (hot journal).
            Dictionary<string, long> expected;
            using (var source = new SqliteConnection(ConnectionString(path, null, foreignKeys: false)))
            {
                source.Open();
                expected = RowCounts(source);
            }

            try
            {
                File.Copy(path, temp);
                using (var copy = new SqliteConnection(ConnectionString(temp, null, foreignKeys: false)))
                {
                    copy.Open();
                    // PRAGMA takes no parameters; the value is hex digits we generated.
                    using var rekey = new SqliteCommand($"PRAGMA rekey = '{DatabaseKey.ToSqlitePassword(key)}';", copy);
                    rekey.ExecuteNonQuery();
                }

                if (Probe(temp) != DatabaseFileState.Encrypted)
                    throw new InvalidOperationException("The database copy was not encrypted.");
                using (var check = new SqliteConnection(ConnectionString(temp, key, foreignKeys: false)))
                {
                    check.Open();
                    using var integrity = new SqliteCommand("PRAGMA integrity_check;", check);
                    if (integrity.ExecuteScalar() as string != "ok")
                        throw new InvalidOperationException("The encrypted copy failed the integrity check.");
                    var actual = RowCounts(check);
                    if (!expected.OrderBy(p => p.Key).SequenceEqual(actual.OrderBy(p => p.Key)))
                        throw new InvalidOperationException("The encrypted copy does not hold the same rows as the original.");
                }

                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        /// <summary>
        /// Encrypts unencrypted backups that earlier versions left next to the database
        /// (<c>attendance.db.v{n}-{time}.bak</c>). Returns how many were encrypted.
        /// </summary>
        public static int EncryptPlaintextBackups(string databasePath, byte[] key)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? ".";
            int count = 0;
            foreach (string backup in Directory.GetFiles(folder, Path.GetFileName(databasePath) + ".*.bak"))
            {
                if (Probe(backup) != DatabaseFileState.Plaintext) continue;
                EncryptFile(backup, key);
                count++;
            }
            return count;
        }

        internal static Dictionary<string, long> RowCounts(SqliteConnection conn)
        {
            var tables = new List<string>();
            using (var list = new SqliteCommand("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';", conn))
            using (var r = list.ExecuteReader())
                while (r.Read()) tables.Add(r.GetString(0));

            var counts = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (string table in tables)
            {
                // Table names come from sqlite_master; quoted as identifiers.
                using var count = new SqliteCommand($"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"")}\";", conn);
                counts[table] = count.ScalarInt64();
            }
            return counts;
        }
    }
}
