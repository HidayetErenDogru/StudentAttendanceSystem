using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Runtime.Versioning;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Phase 2 (.NET 10 migration): checks that the upgraded app still opens and works with a
/// database file created by the original .NET 6 version, and that the SQLite native library
/// loads on the new runtime. Every test uses its own temporary file.
/// </summary>
public class CompatibilityTests : IDisposable
{
    // Schema exactly as the original (.NET 6) version created it.
    private const string LegacySchema = @"
CREATE TABLE Students (
    StudentID      INTEGER PRIMARY KEY AUTOINCREMENT,
    StudentNumber  TEXT UNIQUE,
    FullName       TEXT NOT NULL,
    Department     TEXT,
    ClassLevel     TEXT,
    PhoneNumber    TEXT
);
CREATE TABLE Courses (
    CourseID       INTEGER PRIMARY KEY AUTOINCREMENT,
    CourseCode     TEXT,
    CourseName     TEXT NOT NULL,
    InstructorName TEXT
);
CREATE TABLE Attendance (
    AttendanceID    INTEGER PRIMARY KEY AUTOINCREMENT,
    StudentID       INTEGER NOT NULL,
    CourseID        INTEGER NOT NULL,
    AttendanceDate  TEXT NOT NULL,
    Status          TEXT NOT NULL,
    Notes           TEXT,
    FOREIGN KEY(StudentID) REFERENCES Students(StudentID),
    FOREIGN KEY(CourseID) REFERENCES Courses(CourseID),
    UNIQUE(StudentID, CourseID, AttendanceDate)
);
INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber)
VALUES ('L001', 'Şule Çağlar', 'Yazılım Mühendisliği', '4', NULL),
       ('L002', 'İsmail Öğüt', NULL, NULL, '05550000099');
INSERT INTO Courses (CourseCode, CourseName, InstructorName) VALUES ('LC1', 'Legacy Course', NULL);
INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status, Notes)
VALUES (1, 1, '2025-03-14', 'Present', NULL),
       (2, 1, '2025-03-14', 'Absent', 'old note'),
       (99, 1, '2025-03-15', 'Absent', 'orphan: student 99 was deleted by the old version');";

    private readonly string _path;
    private readonly MigrationReport _report;

    public CompatibilityTests()
    {
        Directory.CreateDirectory(TestDatabase.TempFolder);
        _path = Path.Combine(TestDatabase.TempFolder, $"legacy-{Guid.NewGuid():N}.db");

        // Build the legacy file with a plain connection, the way the old app did
        // (no foreign key enforcement), before the app's Database class sees it.
        using (var conn = new SqliteConnection($"Data Source={_path};Pooling=False;Foreign Keys=False"))
        {
            conn.Open();
            using var cmd = new SqliteCommand(LegacySchema, conn);
            cmd.ExecuteNonQuery();
        }

        Database.UseDatabasePath(_path);
        _report = Database.InitializeDatabase(); // default: seeding enabled, must not touch existing data
    }

    public void Dispose()
    {
        Database.UseDatabasePath(null);
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        try
        {
            File.Delete(_path);
            foreach (var backup in Directory.GetFiles(TestDatabase.TempFolder, Path.GetFileName(_path) + ".*.bak"))
                File.Delete(backup);
        }
        catch (IOException) { /* best effort */ }
    }

    private static long Count(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False;Foreign Keys=False");
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public void Legacy_database_is_upgraded_to_the_latest_schema_version()
    {
        Assert.Equal(0, _report.FromVersion);
        Assert.Equal(Migrations.All.Count, _report.ToVersion);
        Assert.Equal(Migrations.All.Count, Count(_path, "PRAGMA user_version;"));
    }

    [Fact]
    public void Legacy_database_is_backed_up_unchanged_before_the_upgrade()
    {
        Assert.NotNull(_report.BackupPath);
        Assert.True(File.Exists(_report.BackupPath));
        Assert.Equal(0, Count(_report.BackupPath!, "PRAGMA user_version;"));
        Assert.Equal(3, Count(_report.BackupPath!, "SELECT COUNT(*) FROM Attendance;"));   // orphan still in the backup
    }

    [Fact]
    public void Orphan_attendance_is_removed_and_reported()
    {
        Assert.Equal(2, Count(_path, "SELECT COUNT(*) FROM Attendance;"));
        Assert.Contains("v1: removed 1 orphan attendance record(s) (kept in the backup): #3 (student 99, course 1, 2025-03-15, Absent)", _report.Notes);
    }

    [Fact]
    public void Upgrade_enrolls_existing_students_in_existing_courses_so_nobody_disappears()
    {
        Assert.Equal(new[] { "L001", "L002" },
            new EnrollmentRepository().GetStudentsByCourse(1).Select(s => s.StudentNumber).OrderBy(n => n));
        Assert.Contains("v2: enrolled existing students in existing courses (2 enrollment(s))", _report.Notes);
    }

    [Fact]
    public void Existing_absences_count_as_already_notified_after_the_upgrade()
    {
        Assert.Contains("v3: marked existing absences as notified (1 SMS, 0 instructor alert(s))", _report.Notes);

        // The legacy absent student is corrected to Present and then marked Absent again: no new SMS.
        var sender = new FakeNotificationSender();
        var service = TestData.CreateAttendanceService(sender);
        var course = new CourseRepository().GetAll().Single();
        var day = new DateTime(2025, 3, 14);
        foreach (var status in new[] { AttendanceStatus.Present, AttendanceStatus.Absent })
        {
            var sheet = service.LoadSheet(course, day);
            sheet.Entries.Single(e => e.StudentNumber == "L002").Status = status;
            service.Save(sheet);
        }

        Assert.Empty(sender.Notices);
    }

    [Fact]
    public void Attendance_is_indexed_by_lesson()
    {
        Assert.Equal(1, Count(_path, "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='IX_Attendance_Course_Date';"));
    }

    [Fact]
    public void Tests_run_on_net10_with_sqlite_native_library_loaded()
    {
        Assert.True(Environment.Version.Major >= 10, $"Running on .NET {Environment.Version}");

        var target = typeof(Database).Assembly
            .GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
            .Cast<TargetFrameworkAttribute>()
            .Single();
        Assert.Equal(".NETCoreApp,Version=v10.0", target.FrameworkName);

        using var memory = new SqliteConnection("Data Source=:memory:");
        memory.Open();
        Assert.False(string.IsNullOrEmpty(memory.ServerVersion));
    }

    [Fact]
    public void Legacy_database_keeps_its_data_and_is_not_reseeded()
    {
        var students = new StudentRepository().GetAll();
        Assert.Equal(new[] { "L001", "L002" }, students.Select(s => s.StudentNumber).OrderBy(n => n));
        Assert.Contains(students, s => s.FullName == "Şule Çağlar" && s.Department == "Yazılım Mühendisliği");
        Assert.Contains(students, s => s.FullName == "İsmail Öğüt" && s.Department == null);

        Assert.Single(new CourseRepository().GetAll());
    }

    [Fact]
    public void Legacy_attendance_is_readable_in_history()
    {
        var history = new AttendanceRepository().GetHistory(1, new DateTime(2025, 3, 14));

        Assert.Equal(2, history.Count);
        Assert.Contains(history, h => h.FullName == "İsmail Öğüt" && h.Status == AttendanceStatus.Absent);
    }

    [Fact]
    public void Saving_over_legacy_attendance_updates_rows_instead_of_duplicating()
    {
        var repo = new AttendanceRepository();
        var day = new DateTime(2025, 3, 14);

        var changes = repo.SaveAttendance(new List<AttendanceRecord>
        {
            TestData.Record(1, 1, day, AttendanceStatus.Absent),
            TestData.Record(2, 1, day, AttendanceStatus.Absent)
        });

        Assert.Single(changes, c => c.IsNewAbsence);                 // only student 1 is a new absence
        Assert.Equal(2, repo.GetHistory(1, day).Count);               // still two rows
        Assert.Equal(2, repo.GetAbsenceCountByStudentAndCourse(1, 1) + repo.GetAbsenceCountByStudentAndCourse(2, 1));
    }

    [Fact]
    public void Foreign_keys_are_enforced_on_a_legacy_file()
    {
        var bad = TestData.Record(studentId: 999, courseId: 1, new DateTime(2025, 3, 15), AttendanceStatus.Present);

        Assert.Throws<SqliteException>(() => new AttendanceRepository().SaveAttendance(new List<AttendanceRecord> { bad }));
    }

    [Fact]
    public void Deleting_a_legacy_student_removes_their_attendance()
    {
        int removed = new StudentRepository().Delete(2);

        Assert.True(removed > 0);
        Assert.Single(new AttendanceRepository().GetHistory(1, null));
    }

    [Fact]
    public void Legacy_dates_are_read_the_same_under_turkish_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            var statuses = new AttendanceRepository().GetStatusesByCourseAndDate(1, new DateTime(2025, 3, 14));
            Assert.Equal(2, statuses.Count);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
