using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Repositories;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class ForeignKeyAndDeleteTests : IDisposable
{
    private static readonly DateTime Day1 = new(2026, 3, 2);

    private readonly TestDatabase _db = new();
    private readonly StudentRepository _students = new();
    private readonly CourseRepository _courses = new();
    private readonly AttendanceRepository _attendance = new();
    private readonly int _studentA;
    private readonly int _studentB;
    private readonly int _courseX;
    private readonly int _courseY;

    public ForeignKeyAndDeleteTests()
    {
        _studentA = TestData.AddStudent("1001", "A");
        _studentB = TestData.AddStudent("1002", "B");
        _courseX = TestData.AddCourse("X1", "X");
        _courseY = TestData.AddCourse("Y1", "Y");

        _attendance.SaveAttendance(new()
        {
            TestData.Record(_studentA, _courseX, Day1, "Absent"),
            TestData.Record(_studentA, _courseX, Day1.AddDays(1), "Present"),
            TestData.Record(_studentA, _courseY, Day1, "Present"),
            TestData.Record(_studentB, _courseX, Day1, "Present"),
            TestData.Record(_studentB, _courseY, Day1, "Absent"),
        });
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Connections_enforce_foreign_keys()
    {
        Assert.Equal(1, _db.Scalar("PRAGMA foreign_keys;"));
    }

    [Fact]
    public void Attendance_for_unknown_student_is_rejected()
    {
        var ex = Assert.Throws<SqliteException>(() =>
            _attendance.SaveAttendance(new() { TestData.Record(9999, _courseX, Day1, "Present") }));

        Assert.Contains("FOREIGN KEY", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Deleting_a_student_with_raw_sql_is_blocked_while_attendance_exists()
    {
        Assert.Throws<SqliteException>(() => _db.Execute($"DELETE FROM Students WHERE StudentID = {_studentA};"));
    }

    [Fact]
    public void CountAttendanceRecords_counts_only_that_student_or_course()
    {
        Assert.Equal(3, _students.CountAttendanceRecords(_studentA));
        Assert.Equal(2, _students.CountAttendanceRecords(_studentB));
        Assert.Equal(3, _courses.CountAttendanceRecords(_courseX));
        Assert.Equal(2, _courses.CountAttendanceRecords(_courseY));
    }

    [Fact]
    public void Deleting_a_student_removes_only_their_attendance()
    {
        int deleted = _students.Delete(_studentA);

        Assert.Equal(1, deleted);
        Assert.Equal(0, _db.Scalar($"SELECT COUNT(*) FROM Attendance WHERE StudentID = {_studentA};"));
        Assert.Equal(2, _db.Scalar($"SELECT COUNT(*) FROM Attendance WHERE StudentID = {_studentB};"));
        Assert.Equal("1002", Assert.Single(_students.GetAll()).StudentNumber);
    }

    [Fact]
    public void Deleting_a_course_removes_only_its_attendance()
    {
        int deleted = _courses.Delete(_courseX);

        Assert.Equal(1, deleted);
        Assert.Equal(0, _db.Scalar($"SELECT COUNT(*) FROM Attendance WHERE CourseID = {_courseX};"));
        Assert.Equal(2, _db.Scalar($"SELECT COUNT(*) FROM Attendance WHERE CourseID = {_courseY};"));
    }

    [Fact]
    public void Deleting_a_missing_student_returns_zero_and_changes_nothing()
    {
        Assert.Equal(0, _students.Delete(9999));
        Assert.Equal(5, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }

    [Fact]
    public void Failed_student_delete_is_rolled_back()
    {
        // Make the second statement of the transaction fail after attendance rows were deleted.
        _db.Execute("CREATE TRIGGER block_student_delete BEFORE DELETE ON Students " +
                    "BEGIN SELECT RAISE(ABORT, 'blocked for test'); END;");

        Assert.Throws<SqliteException>(() => _students.Delete(_studentA));

        Assert.Equal(3, _db.Scalar($"SELECT COUNT(*) FROM Attendance WHERE StudentID = {_studentA};"));
        Assert.Equal(2, _db.Scalar("SELECT COUNT(*) FROM Students;"));
    }

    [Fact]
    public void Failed_course_delete_is_rolled_back()
    {
        _db.Execute("CREATE TRIGGER block_course_delete BEFORE DELETE ON Courses " +
                    "BEGIN SELECT RAISE(ABORT, 'blocked for test'); END;");

        Assert.Throws<SqliteException>(() => _courses.Delete(_courseX));

        Assert.Equal(3, _db.Scalar($"SELECT COUNT(*) FROM Attendance WHERE CourseID = {_courseX};"));
        Assert.Equal(2, _db.Scalar("SELECT COUNT(*) FROM Courses;"));
    }
}
