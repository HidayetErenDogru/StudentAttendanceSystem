using System;
using Microsoft.Data.Sqlite;
using System.IO;

namespace StudentAttendanceSystem.Data
{
    public static class Database
    {
        private static readonly string DbFileName = "attendance.db";
        private static string? _databasePathOverride;

        /// <summary>
        /// Points the application at a different database file (used by automated tests).
        /// Pass <c>null</c> to return to the default location next to the executable.
        /// </summary>
        public static void UseDatabasePath(string? path)
        {
            _databasePathOverride = path;
        }

        public static string GetDatabasePath()
        {
            if (!string.IsNullOrWhiteSpace(_databasePathOverride))
                return _databasePathOverride;

            string basePath = AppDomain.CurrentDomain.BaseDirectory;
            string dataFolder = Path.Combine(basePath, "Data");

            if (!Directory.Exists(dataFolder))
                Directory.CreateDirectory(dataFolder);

            return Path.Combine(dataFolder, DbFileName);
        }

        public static string GetConnectionString() => ConnectionStringFor(GetDatabasePath());

        /// <summary>
        /// Connection string for a database file. Foreign keys are enforced on every connection.
        /// Pooling is off: each repository call opens and closes its own connection, and a closed
        /// connection must not keep the file locked (backups, tests that delete their files).
        /// </summary>
        public static string ConnectionStringFor(string path) => new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = false
        }.ToString();

        public static SqliteConnection GetConnection()
        {
            return new SqliteConnection(GetConnectionString());
        }

        /// <summary>
        /// Creates the original tables if needed, upgrades the schema to the latest version
        /// (backing up an existing file first) and optionally adds demo data to an empty database.
        /// </summary>
        public static MigrationReport InitializeDatabase(bool seedDemoData = true)
        {
            string dbPath = GetDatabasePath();

            // Opening the connection creates a missing file.
            bool hadData = File.Exists(dbPath) && new FileInfo(dbPath).Length > 0;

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

            // Seed initial data if tables are empty
            if (seedDemoData && !IsSeeded(conn))
            {
                SeedData(conn);
            }

            return report;
        }

        private static bool IsSeeded(SqliteConnection conn)
        {
            using var cmd = new SqliteCommand("SELECT COUNT(*) FROM Students;", conn);
            long count = cmd.ScalarInt64();
            return count > 0;
        }

        private static void SeedData(SqliteConnection conn)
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
                using var cmd = new SqliteCommand(sql, conn);
                cmd.ExecuteNonQuery();
            }

            foreach (var sql in courseInserts)
            {
                using var cmd = new SqliteCommand(sql, conn);
                cmd.ExecuteNonQuery();
            }

            // Every demo student takes every demo course.
            using (var cmd = new SqliteCommand(
                "INSERT INTO Enrollments (StudentID, CourseID) SELECT S.StudentID, C.CourseID FROM Students S CROSS JOIN Courses C;", conn))
            {
                cmd.ExecuteNonQuery();
            }
        }
    }
}
