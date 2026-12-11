using System;
using Microsoft.Data.Sqlite;
using System.IO;

namespace StudentAttendanceSystem.Data
{
    /// <summary>
    /// The database file and its encryption. The file is encrypted with SQLite3 Multiple Ciphers
    /// (ChaCha20-Poly1305) using a random 256-bit key. The key is kept next to the database in
    /// <c>attendance.db.key</c>, protected by Windows DPAPI for this computer; an administrator
    /// keeps the same key as a recovery key, which opens the database on another computer.
    /// </summary>
    public static class Database
    {
        private static readonly string DbFileName = "attendance.db";
        private static string? _databasePathOverride;
        private static IKeyProtector _protector = DpapiKeyProtector.LocalMachine;
        private static byte[]? _key;

        /// <summary>
        /// Points the application at a different database file (used by automated tests).
        /// Pass <c>null</c> to return to the default location next to the executable.
        /// </summary>
        public static void UseDatabasePath(string? path)
        {
            _databasePathOverride = path;
            _key = null;
        }

        /// <summary>Replaces DPAPI (tests simulate "another computer" with it). Null restores DPAPI.</summary>
        public static void UseKeyProtector(IKeyProtector? protector)
        {
            _protector = protector ?? DpapiKeyProtector.LocalMachine;
            _key = null;
        }

        public static string GetDatabasePath()
        {
            if (!string.IsNullOrWhiteSpace(_databasePathOverride))
                return _databasePathOverride;

            string dataFolder = GetDataFolder();

            if (!Directory.Exists(dataFolder))
                Directory.CreateDirectory(dataFolder);

            return Path.Combine(dataFolder, DbFileName);
        }

        /// <summary>
        /// The folder of the database, without creating it: <c>Data</c> next to the program, or the
        /// folder of a database elsewhere (tests).
        /// </summary>
        public static string GetDataFolder() =>
            !string.IsNullOrWhiteSpace(_databasePathOverride)
                ? Path.GetDirectoryName(Path.GetFullPath(_databasePathOverride)) ?? "."
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");

        /// <summary>
        /// Why the database can not be kept in <paramref name="folder"/>, or null when it can: the
        /// folder can be created, a file can be written in it, and a database file already there
        /// can be opened for writing. Leaves nothing behind but the folder.
        /// </summary>
        /// <remarks>
        /// A program extracted to a folder that normal users can only read (such as Program Files)
        /// would otherwise fail at the first write with a technical error.
        /// </remarks>
        public static Exception? CheckDataFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}.tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }

                // Shared like SQLite opens it, so a database in use by another window still passes.
                string database = Path.Combine(folder, DbFileName);
                if (File.Exists(database))
                    using (new FileStream(database, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) { }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException or System.Security.SecurityException)
            {
                return ex;
            }
        }

        /// <summary>
        /// Where backups are kept: <c>Data\Backups</c> for the application's database, and
        /// <c>{database}.backups</c> for a database elsewhere (tests), so each keeps its own.
        /// </summary>
        public static string GetBackupFolder() =>
            string.IsNullOrWhiteSpace(_databasePathOverride)
                ? Path.Combine(Path.GetDirectoryName(GetDatabasePath()) ?? ".", "Backups")
                : _databasePathOverride + ".backups";

        /// <summary>The key file of a database: <c>attendance.db.key</c> next to <c>attendance.db</c>.</summary>
        public static string KeyFilePath(string databasePath) => databasePath + ".key";

        private static DatabaseKeyStore KeyStore() => new(KeyFilePath(GetDatabasePath()), _protector);

        public static string GetConnectionString() => ConnectionStringFor(GetDatabasePath());

        /// <summary>
        /// Connection string for a file encrypted with the current database's key. Foreign keys
        /// are enforced unless turned off. Pooling is off: each repository call opens and closes
        /// its own connection, and a closed connection must not keep the file locked.
        /// </summary>
        public static string ConnectionStringFor(string path, bool foreignKeys = true) =>
            DatabaseEncryption.ConnectionString(path, CurrentKey(), foreignKeys);

        /// <summary>
        /// Collation for sorting names (<c>ORDER BY FullName COLLATE NAME</c>): the alphabet of the interface
        /// language, ignoring case. SQLite itself compares bytes, which put "İrem" after "Kaan" and "Şule"
        /// after "Zeynep". Only queries use it, never the schema, so other tools can still open the file.
        /// </summary>
        public const string NameCollation = "NAME";

        public static SqliteConnection GetConnection()
        {
            var connection = new SqliteConnection(GetConnectionString());
            connection.CreateCollation(NameCollation, CompareNames);
            return connection;
        }

        /// <summary>Names in the order of the interface language; equal names in a fixed order.</summary>
        public static int CompareNames(string? x, string? y)
        {
            int result = Localization.L.Culture.CompareInfo.Compare(x, y, System.Globalization.CompareOptions.IgnoreCase);
            return result != 0 ? result : string.CompareOrdinal(x, y);
        }

        /// <summary>The key of the current database, for copying it (backups).</summary>
        internal static byte[] CurrentKeyForBackups() => CurrentKey();

        /// <summary>The key of the current database: read from the key file the first time.</summary>
        /// <exception cref="DatabaseLockedException">The key file is missing or can not be read here.</exception>
        private static byte[] CurrentKey()
        {
            if (_key != null) return _key;
            _key = KeyStore().TryLoad(out var problem) ?? throw new DatabaseLockedException(problem);
            return _key;
        }

        // ---- recovery key ----------------------------------------------------------------------

        /// <summary>The recovery key of the open database (the database key in a form to write down).</summary>
        public static string GetRecoveryKey() => DatabaseKey.ToRecoveryKey(CurrentKey());

        public static bool IsRecoveryKeyConfirmed() => KeyStore().IsRecoveryKeyConfirmed();

        /// <summary>An administrator confirmed that the recovery key is stored in a safe place.</summary>
        public static void ConfirmRecoveryKey()
        {
            CurrentKey();
            KeyStore().SetRecoveryKeyConfirmed();
        }

        /// <summary>
        /// Opens a database whose key file is missing or can not be read on this computer with the
        /// recovery key. On success the key is stored for this computer (protected) and true is returned;
        /// nothing is written when the recovery key is invalid or does not open the database.
        /// </summary>
        public static bool UnlockWithRecoveryKey(string? recoveryKey)
        {
            var key = DatabaseKey.TryParseRecoveryKey(recoveryKey);
            string path = GetDatabasePath();
            if (key == null || DatabaseEncryption.Probe(path) != DatabaseFileState.Encrypted || !DatabaseEncryption.KeyOpens(path, key))
                return false;
            KeyStore().Save(key, recoveryKeyConfirmed: true);   // the administrator has it: they just typed it
            _key = key;
            return true;
        }

        // ---- opening and upgrading ---------------------------------------------------------------

        /// <summary>
        /// Opens the database, creating it encrypted if it does not exist and encrypting it (and the
        /// backups next to it) if an earlier version left it unencrypted. Then creates the original
        /// tables if needed, upgrades the schema to the latest version (backing up an existing file
        /// first) and optionally adds demo data to an empty database.
        /// </summary>
        /// <exception cref="DatabaseLockedException">The database is encrypted and its key is missing, unreadable or wrong.</exception>
        public static MigrationReport InitializeDatabase(bool seedDemoData = false)
        {
            string dbPath = GetDatabasePath();
            var store = KeyStore();
            var state = DatabaseEncryption.Probe(dbPath);
            var stored = store.TryLoad(out var problem);
            bool encryptedExisting = false;

            if (state == DatabaseFileState.Encrypted)
            {
                if (stored == null) throw new DatabaseLockedException(problem);
                if (!DatabaseEncryption.KeyOpens(dbPath, stored)) throw new DatabaseLockedException(KeyProblem.WrongKey);
                _key = stored;
            }
            else
            {
                if (stored == null && problem == KeyProblem.Unreadable)
                    throw new DatabaseLockedException(problem);     // never overwrite a key file we can not read
                if (stored == null)
                {
                    // The key file is written before anything is encrypted with the key.
                    stored = DatabaseKey.Generate();
                    store.Save(stored, recoveryKeyConfirmed: false);
                }
                _key = stored;
                if (state == DatabaseFileState.Plaintext)
                {
                    DatabaseEncryption.EncryptFile(dbPath, stored);
                    encryptedExisting = true;
                }
            }
            int encryptedBackups = DatabaseEncryption.EncryptPlaintextBackups(dbPath, _key);

            bool hadData = state is DatabaseFileState.Plaintext or DatabaseFileState.Encrypted;

            using var conn = GetConnection();
            conn.Open();

            string createStudents = @"
CREATE TABLE IF NOT EXISTS Students (
    StudentID      INTEGER PRIMARY KEY AUTOINCREMENT,
    StudentNumber  TEXT UNIQUE,
    FullName       TEXT NOT NULL,
    Department     TEXT,
    ClassLevel     TEXT,
    PhoneNumber    TEXT
);";

            string createCourses = @"
CREATE TABLE IF NOT EXISTS Courses (
    CourseID       INTEGER PRIMARY KEY AUTOINCREMENT,
    CourseCode     TEXT,
    CourseName     TEXT NOT NULL,
    InstructorName TEXT
);";

            string createAttendance = @"
CREATE TABLE IF NOT EXISTS Attendance (
    AttendanceID    INTEGER PRIMARY KEY AUTOINCREMENT,
    StudentID       INTEGER NOT NULL,
    CourseID        INTEGER NOT NULL,
    AttendanceDate  TEXT NOT NULL,
    Status          TEXT NOT NULL,
    Notes           TEXT,
    FOREIGN KEY(StudentID) REFERENCES Students(StudentID),
    FOREIGN KEY(CourseID) REFERENCES Courses(CourseID),
    UNIQUE(StudentID, CourseID, AttendanceDate)
);";

            using (var cmd = new SqliteCommand(createStudents, conn))
                cmd.ExecuteNonQuery();

            using (var cmd = new SqliteCommand(createCourses, conn))
                cmd.ExecuteNonQuery();

            using (var cmd = new SqliteCommand(createAttendance, conn))
                cmd.ExecuteNonQuery();

            // Bring the original (version 0) schema up to date.
            var report = new SchemaMigrator(Migrations.All).Migrate(conn, dbPath, backupBeforeUpgrade: hadData);
            report = report with { EncryptedExistingDatabase = encryptedExisting, EncryptedBackups = encryptedBackups };

            // Seed initial data if tables are empty
            if (seedDemoData && !IsSeeded(conn))
            {
                SeedData(conn);
            }

            return report;
        }

        /// <summary>
        /// Adds the fictional demo data (10 students, 4 courses, every student in every course), offered
        /// when the first administrator is created. Only into a database without students and courses,
        /// so it never mixes with real data; false when nothing was added. All or nothing.
        /// </summary>
        public static bool AddDemoData()
        {
            using var conn = GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();
            using (var count = new SqliteCommand("SELECT (SELECT COUNT(*) FROM Students) + (SELECT COUNT(*) FROM Courses);", conn, tx))
                if (count.ScalarInt64() > 0) return false;
            SeedData(conn, tx);
            tx.Commit();
            return true;
        }

        private static bool IsSeeded(SqliteConnection conn)
        {
            using var cmd = new SqliteCommand("SELECT COUNT(*) FROM Students;", conn);
            long count = cmd.ScalarInt64();
            return count > 0;
        }

        private static void SeedData(SqliteConnection conn, SqliteTransaction? tx = null)
        {
            // Demo data: all names and phone numbers below are fictional.
            // Phone numbers use the reserved-looking 0555 000 00xx range so they are clearly not real.

            // 10 students
            string[] studentInserts =
            {
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250101','Ali Yılmaz','Software Engineering','4','05550000001');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250102','Ayşe Öztürk','Software Engineering','4','05550000002');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250103','Can Erdem','Software Engineering','4','05550000003');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250104','Deniz Aksoy','Software Engineering','4','05550000004');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250105','Ece Kılıç','Software Engineering','4','05550000005');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250106','Furkan Güneş','Software Engineering','4','05550000006');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250107','Gizem Polat','Software Engineering','4','05550000007');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250108','Hakan Tunç','Software Engineering','4','05550000008');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250109','İrem Şener','Software Engineering','4','05550000009');",
                "INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber) VALUES ('20250110','Kaan Uçar','Software Engineering','4','05550000010');"
            };

            // 4 courses
            string[] courseInserts =
            {
                "INSERT INTO Courses (CourseCode, CourseName, InstructorName) VALUES ('SPM401','Software Project Management','Dr. Instructor A');",
                "INSERT INTO Courses (CourseCode, CourseName, InstructorName) VALUES ('OS302','Operating Systems','Dr. Instructor B');",
                "INSERT INTO Courses (CourseCode, CourseName, InstructorName) VALUES ('CYB345','Cyber Security','Dr. Instructor C');",
                "INSERT INTO Courses (CourseCode, CourseName, InstructorName) VALUES ('PY201','Python Programming','Dr. Instructor A');"
            };

            foreach (var sql in studentInserts)
            {
                using var cmd = new SqliteCommand(sql, conn, tx);
                cmd.ExecuteNonQuery();
            }

            foreach (var sql in courseInserts)
            {
                using var cmd = new SqliteCommand(sql, conn, tx);
                cmd.ExecuteNonQuery();
            }

            // Every demo student takes every demo course.
            using (var cmd = new SqliteCommand(
                "INSERT INTO Enrollments (StudentID, CourseID) SELECT S.StudentID, C.CourseID FROM Students S CROSS JOIN Courses C;", conn, tx))
            {
                cmd.ExecuteNonQuery();
            }
        }
    }
}
