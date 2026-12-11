using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using Xunit;

// Database is a static class with a single global path, so tests must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Creates a fresh, throw-away SQLite file in the system temp folder for one test
/// and deletes it afterwards. The application's real database is never touched.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    public static readonly string TempFolder =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "StudentAttendanceSystem.Tests");

    public string Path { get; }

    public TestDatabase(bool seedDemoData = false)
    {
        Directory.CreateDirectory(TempFolder);
        Path = System.IO.Path.Combine(TempFolder, $"{Guid.NewGuid():N}.db");

        Database.UseDatabasePath(Path);
        Database.InitializeDatabase(seedDemoData);
    }

    /// <summary>Runs a raw SQL statement against the test database.</summary>
    public void Execute(string sql)
    {
        using var conn = Database.GetConnection();
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    public string? ScalarText(string sql)
    {
        using var conn = Database.GetConnection();
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        return cmd.ExecuteScalar() as string;
    }

    public long Scalar(string sql)
    {
        using var conn = Database.GetConnection();
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public void Dispose()
    {
        Database.UseDatabasePath(null);
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        try { File.Delete(Path); } catch (IOException) { /* best effort */ }
    }
}

/// <summary>Small helpers to create test rows and get their generated IDs.</summary>
public static class TestData
{
    public static int AddStudent(string number, string name = "Test Student", string? phone = null)
    {
        var repo = new StudentRepository();
        repo.Add(new Student { StudentNumber = number, FullName = name, PhoneNumber = phone });
        return repo.GetAll().Single(s => s.StudentNumber == number).StudentID;
    }

    public static int AddCourse(string code, string name = "Test Course")
    {
        var repo = new CourseRepository();
        repo.Add(new Course { CourseCode = code, CourseName = name });
        return repo.GetAll().Single(c => c.CourseCode == code).CourseID;
    }

    /// <summary>The attendance service wired to the real repositories and the given sender.</summary>
    public static StudentAttendanceSystem.Services.AttendanceService CreateAttendanceService(
        StudentAttendanceSystem.Services.INotificationSender sender, StudentAttendanceSystem.Services.Authorizer? access = null) =>
        new(new EnrollmentRepository(), new AttendanceRepository(), new NotificationLogRepository(), sender, access ?? TestAccess.DatabaseAdmin());

    /// <summary>Enrolls the students in the course (keeps students who are already enrolled).</summary>
    public static void Enroll(int courseId, params int[] studentIds)
    {
        var repo = new EnrollmentRepository();
        repo.SetEnrollments(courseId, repo.GetEnrolledStudentIds(courseId).Concat(studentIds));
    }

    public static AttendanceRecord Record(int studentId, int courseId, DateTime date, string status) => new()
    {
        StudentID = studentId,
        CourseID = courseId,
        AttendanceDate = date,
        Status = status
    };
}
