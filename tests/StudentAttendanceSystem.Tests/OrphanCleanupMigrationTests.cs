using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Migration 1 deletes attendance whose student or course is gone. It must back the file up
/// first, report exactly which rows it removed, keep every valid row, and roll back on failure.
/// </summary>
public class OrphanCleanupMigrationTests
{
    // Students 1-2 and course 1 exist. Row 3 has a deleted student, row 4 a deleted course,
    // row 5 both. Rows 1, 2 and 6 are valid and must survive.
    private const string Data = @"
INSERT INTO Students (StudentNumber, FullName) VALUES ('A1', 'Ali'), ('B2', 'Banu');
INSERT INTO Courses (CourseCode, CourseName) VALUES ('C1', 'Course');
INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES
    (1, 1, '2025-01-06', 'Present'),
    (2, 1, '2025-01-06', 'Absent'),
    (77, 1, '2025-01-06', 'Absent'),
    (1, 55, '2025-01-07', 'Present'),
    (88, 66, '2025-01-08', 'Excused'),
    (2, 1, '2025-01-13', 'Present');";

    private const string ExpectedNote =
        "v1: removed 3 orphan attendance record(s) (kept in the backup): " +
        "#3 (student 77, course 1, 2025-01-06, Absent), " +
        "#4 (student 1, course 55, 2025-01-07, Present), " +
        "#5 (student 88, course 66, 2025-01-08, Excused)";

    [Fact]
    public void Report_lists_exactly_the_removed_records()
    {
        using var db = new LegacyDatabase(Data);

        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.Contains(ExpectedNote, report.Notes);
    }

    [Fact]
    public void Only_orphans_are_removed_and_valid_rows_are_untouched()
    {
        using var db = new LegacyDatabase(Data);

        Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(new long[] { 1, 2, 6 }, LegacyDatabase.AttendanceIds(db.Path));
        Assert.Equal(0, db.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_check;"));
    }

    [Fact]
    public void Backup_is_taken_before_anything_is_deleted()
    {
        using var db = new LegacyDatabase(Data);

        var report = Database.InitializeDatabase(seedDemoData: false);

        string backup = Assert.Single(db.Backups());
        Assert.Equal(report.BackupPath, backup);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, LegacyDatabase.AttendanceIds(backup));   // orphans included
        Assert.Equal(0, LegacyDatabase.Scalar(backup, "PRAGMA user_version;"));
        Assert.Equal(0, LegacyDatabase.Scalar(backup, "SELECT COUNT(*) FROM sqlite_master WHERE name='IX_Attendance_Course_Date';"));
    }

    [Fact]
    public void Failure_during_cleanup_rolls_back_and_stops_the_upgrade()
    {
        using var db = new LegacyDatabase(Data);
        // Simulate a failure in the middle of migration 1: deleting attendance is refused.
        db.Execute("CREATE TRIGGER BlockDelete BEFORE DELETE ON Attendance BEGIN SELECT RAISE(ABORT, 'simulated failure'); END;");

        var ex = Assert.Throws<SqliteException>(() => Database.InitializeDatabase(seedDemoData: false));

        Assert.Contains("simulated failure", ex.Message);
        Assert.Equal(0, db.Scalar("PRAGMA user_version;"));                                     // still version 0
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, LegacyDatabase.AttendanceIds(db.Path));   // nothing deleted
        Assert.Equal(0, db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name IN ('IX_Attendance_Course_Date','Enrollments','Notifications');"));
        Assert.Single(db.Backups());                                                            // backup was already made
    }

    [Fact]
    public void Upgrade_succeeds_once_the_cause_of_the_failure_is_gone()
    {
        using var db = new LegacyDatabase(Data);
        db.Execute("CREATE TRIGGER BlockDelete BEFORE DELETE ON Attendance BEGIN SELECT RAISE(ABORT, 'simulated failure'); END;");
        Assert.Throws<SqliteException>(() => Database.InitializeDatabase(seedDemoData: false));

        db.Execute("DROP TRIGGER BlockDelete;");
        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.Equal(0, report.FromVersion);
        Assert.Equal(Migrations.All.Count, report.ToVersion);
        Assert.Equal(new long[] { 1, 2, 6 }, LegacyDatabase.AttendanceIds(db.Path));
    }

    [Fact]
    public void Database_without_orphans_reports_nothing_for_migration_1()
    {
        using var db = new LegacyDatabase(@"
INSERT INTO Students (StudentNumber, FullName) VALUES ('A1', 'Ali');
INSERT INTO Courses (CourseCode, CourseName) VALUES ('C1', 'Course');
INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES (1, 1, '2025-01-06', 'Present');");

        var report = Database.InitializeDatabase(seedDemoData: false);

        Assert.DoesNotContain(report.Notes, n => n.StartsWith("v1:"));
        Assert.Equal(1, db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }

    [Fact]
    public void A_long_list_of_orphans_is_shortened_in_the_report()
    {
        var rows = string.Join(",", Enumerable.Range(1, 25).Select(i => $"({100 + i}, 1, '2025-02-{i:00}', 'Absent')"));
        using var db = new LegacyDatabase(@"
INSERT INTO Courses (CourseCode, CourseName) VALUES ('C1', 'Course');
INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status) VALUES " + rows + ";");

        var report = Database.InitializeDatabase(seedDemoData: false);

        string note = Assert.Single(report.Notes, n => n.StartsWith("v1:"));
        Assert.StartsWith("v1: removed 25 orphan attendance record(s)", note);
        Assert.EndsWith(", ... and 5 more", note);
        Assert.Equal(0, db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }
}
