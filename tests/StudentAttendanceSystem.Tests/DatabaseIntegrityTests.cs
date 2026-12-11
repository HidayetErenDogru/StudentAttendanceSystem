using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;
using StudentAttendanceSystem.Data;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Schema integrity across the upgrade path: a fresh database and an upgraded one must be
/// identical, every intermediate version must upgrade, failures in later migrations roll back,
/// and the tables' own constraints protect the data.
/// </summary>
public class DatabaseIntegrityTests
{
    private const string LegacyData = @"
INSERT INTO Students (StudentNumber, FullName) VALUES ('1', 'Ali'), ('2', 'Banu');
INSERT INTO Courses (CourseCode, CourseName) VALUES ('C1', 'Course');
INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES
    (1, 1, '2025-01-06', 'Absent'), (2, 1, '2025-01-06', 'Present'), (9, 1, '2025-01-06', 'Absent');";

    /// <summary>Tables and indexes as SQLite stores them, with whitespace and IF NOT EXISTS normalized.</summary>
    private static List<string> Schema(string path)
    {
        var items = new List<string>();
        using var conn = new SqliteConnection(TestSql.ConnectionString(path));
        conn.Open();
        using var cmd = new SqliteCommand(
            "SELECT type || ' ' || name || ': ' || sql FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY type, name;", conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string sql = Regex.Replace(reader.GetString(0), @"\s+", " ");
            items.Add(sql.Replace("IF NOT EXISTS ", "").Replace("( ", "(").Replace(" )", ")"));
        }
        return items;
    }

    private static void ExpectIntact(string path)
    {
        Assert.Equal(Migrations.All.Count, LegacyDatabase.Scalar(path, "PRAGMA user_version;"));
        Assert.Equal(0, LegacyDatabase.Scalar(path, "SELECT COUNT(*) FROM pragma_foreign_key_check;"));
        using var conn = new SqliteConnection(TestSql.ConnectionString(path));
        conn.Open();
        using var cmd = new SqliteCommand("PRAGMA integrity_check;", conn);
        Assert.Equal("ok", cmd.ExecuteScalar());
    }

    // ---- upgrade path ------------------------------------------------------------

    [Fact]
    public void Upgraded_legacy_schema_is_identical_to_a_fresh_schema()
    {
        List<string> fresh;
        using (var db = new TestDatabase())
            fresh = Schema(db.Path);

        using var legacy = new LegacyDatabase(LegacyData);
        Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(fresh, Schema(legacy.Path));
        Assert.Contains(fresh, s => s.StartsWith("table Enrollments"));
        Assert.Contains(fresh, s => s.StartsWith("index UX_Notifications_Lesson"));
        ExpectIntact(legacy.Path);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Database_left_at_an_intermediate_version_upgrades_to_the_latest(int stoppedAt)
    {
        using var legacy = new LegacyDatabase(LegacyData);
        // An earlier (unencrypted) version of the application stopped after migration {stoppedAt}.
        using (var conn = new SqliteConnection(DatabaseEncryption.ConnectionString(legacy.Path, null)))
        {
            conn.Open();
            new SchemaMigrator(Migrations.All.Take(stoppedAt).ToList()).Migrate(conn, legacy.Path, backupBeforeUpgrade: false);
        }

        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(stoppedAt, report.FromVersion);
        Assert.True(report.EncryptedExistingDatabase);
        Assert.Equal(Migrations.All.Count, report.ToVersion);
        Assert.Equal(2, legacy.Scalar("SELECT COUNT(*) FROM Enrollments;"));
        Assert.Equal(1, legacy.Scalar("SELECT COUNT(*) FROM Notifications WHERE Kind='StudentAbsence';"));
        ExpectIntact(legacy.Path);
    }

    [Theory]
    [InlineData("Enrollments", 1)]     // migration 2 can not create its table
    [InlineData("Notifications", 2)]   // migration 3 can not create its table
    public void Failure_in_a_later_migration_keeps_the_completed_versions(string blockingTable, int expectedVersion)
    {
        using var legacy = new LegacyDatabase(LegacyData);
        legacy.Execute($"CREATE TABLE {blockingTable} (Unrelated TEXT);");

        Assert.Throws<SqliteException>(() => Database.InitializeDatabase(seedDemoData: false));

        Assert.Equal(expectedVersion, legacy.Scalar("PRAGMA user_version;"));
        Assert.Equal(2, legacy.Scalar("SELECT COUNT(*) FROM Attendance;"));                       // v1 cleanup was committed
        Assert.Equal(1, legacy.Scalar($"SELECT COUNT(*) FROM pragma_table_info('{blockingTable}');")); // untouched, 1 column
        Assert.Single(legacy.Backups());
    }

    [Fact]
    public void Database_from_a_newer_version_is_refused_with_no_backup_and_no_change()
    {
        using var legacy = new LegacyDatabase(LegacyData);
        legacy.Execute("PRAGMA user_version = 99;");

        var ex = Assert.Throws<DatabaseVersionException>(() => Database.InitializeDatabase());

        Assert.Contains("schema version 99", ex.Message);
        Assert.Empty(legacy.Backups());
        Assert.Equal(3, legacy.Scalar("SELECT COUNT(*) FROM Attendance;"));
        Assert.Equal(0, legacy.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name='Enrollments';"));
    }

    // ---- backups ------------------------------------------------------------------

    [Fact]
    public void Fresh_or_up_to_date_databases_are_not_backed_up()
    {
        using var db = new TestDatabase(seedDemoData: true);       // fresh file
        var again = Database.InitializeDatabase();                 // already latest

        Assert.Null(again.BackupPath);
        Assert.Empty(Directory.GetFiles(TestDatabase.TempFolder, Path.GetFileName(db.Path) + ".*.bak"));
    }

    [Fact]
    public void An_empty_existing_file_is_treated_as_a_new_database()
    {
        string path = Path.Combine(TestDatabase.TempFolder, $"empty-{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(TestDatabase.TempFolder);
        File.WriteAllBytes(path, Array.Empty<byte>());
        try
        {
            Database.UseDatabasePath(path);
            var report = Database.InitializeDatabase(seedDemoData: false);

            Assert.Null(report.BackupPath);
            Assert.Equal(Migrations.All.Count, report.ToVersion);
        }
        finally
        {
            Database.UseDatabasePath(null);
            TestSql.DeleteDatabaseFiles(path);
        }
    }

    // ---- table constraints ----------------------------------------------------------

    [Theory]
    [InlineData("INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt) VALUES ('Email', 1, '2026-01-01', 1, 'x');")]
    [InlineData("INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt) VALUES ('StudentAbsence', 1, '2026-01-01', NULL, 'x');")]
    [InlineData("INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt) VALUES ('InstructorAlert', 1, '2026-01-01', 1, 'x');")]
    [InlineData("INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt) VALUES ('InstructorAlert', 1, '2026-01-02', NULL, 'x'), ('InstructorAlert', 1, '2026-01-02', NULL, 'y');")]
    [InlineData("INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt) VALUES ('StudentAbsence', 99, '2026-01-01', 1, 'x');")]
    [InlineData("INSERT INTO Enrollments (StudentID, CourseID) VALUES (1, 1), (1, 1);")]
    [InlineData("INSERT INTO Enrollments (StudentID, CourseID) VALUES (1, 99);")]
    [InlineData("INSERT INTO Enrollments (StudentID, CourseID) VALUES (99, 1);")]
    [InlineData("INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2026-01-01', 'Present'), (1, 1, '2026-01-01', 'Absent');")]
    [InlineData("INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2026-01-01', 'Late');")]
    [InlineData("INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2026-01-01', 'absent');")]
    [InlineData("INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2026-01-01', 'Present'); UPDATE Attendance SET Status = 'Late';")]
    [InlineData("INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2026-01-01', 'Present'); INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2026-01-01', 'Late') ON CONFLICT(StudentID, CourseID, AttendanceDate) DO UPDATE SET Status = excluded.Status;")]
    public void Invalid_rows_are_rejected_by_the_database(string sql)
    {
        using var db = new TestDatabase();
        TestData.AddStudent("1");
        TestData.AddCourse("C1");

        Assert.Throws<SqliteException>(() => db.Execute(sql));
    }

    // Regression (audit O4): statuses were checked nowhere. Version 8 adds triggers; rows saved
    // before keep their value (nothing is guessed) and are named in the upgrade report.
    [Fact]
    public void Upgrading_to_version_8_keeps_rows_with_an_unknown_status_and_reports_them()
    {
        using var db = new TestDatabase();
        int student = TestData.AddStudent("1");
        int course = TestData.AddCourse("C1");
        db.Execute(TestSql.UndoVersion8 + " PRAGMA user_version = 7;");
        db.Execute($"INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES ({student}, {course}, '2025-01-06', 'Late');");

        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(7, report.FromVersion);
        Assert.Equal(Migrations.All.Count, report.ToVersion);
        Assert.Equal("Late", db.ScalarText("SELECT Status FROM Attendance;"));
        Assert.Contains(report.Notes, n => n.StartsWith("v8: ", StringComparison.Ordinal) && n.Contains("1 attendance record", StringComparison.Ordinal));
        Assert.Throws<SqliteException>(() => db.Execute("UPDATE Attendance SET Status = 'Unknown';"));
        db.Execute("UPDATE Attendance SET Status = 'Absent';");     // correcting it is allowed
    }
}
