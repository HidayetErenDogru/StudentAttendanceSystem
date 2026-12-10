using StudentAttendanceSystem.Repositories;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class AttendanceRepositoryTests : IDisposable
{
    private static readonly DateTime Day1 = new(2026, 3, 2);

    private readonly TestDatabase _db = new();
    private readonly AttendanceRepository _repo = new();
    private readonly int _studentId;
    private readonly int _otherStudentId;
    private readonly int _courseId;
    private readonly int _otherCourseId;

    public AttendanceRepositoryTests()
    {
        _studentId = TestData.AddStudent("1001");
        _otherStudentId = TestData.AddStudent("1002");
        _courseId = TestData.AddCourse("SE101");
        _otherCourseId = TestData.AddCourse("SE102");
    }

    public void Dispose() => _db.Dispose();

    private void RecordAbsences(int studentId, int courseId, int count)
    {
        for (int i = 0; i < count; i++)
        {
            _repo.SaveAttendance(new() { TestData.Record(studentId, courseId, Day1.AddDays(i), "Absent") });
        }
    }

    [Fact]
    public void SaveAttendance_stores_one_row_per_student()
    {
        _repo.SaveAttendance(new()
        {
            TestData.Record(_studentId, _courseId, Day1, "Present"),
            TestData.Record(_otherStudentId, _courseId, Day1, "Absent")
        });

        Assert.Equal(2, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Attendance WHERE Status='Absent';"));
    }

    [Fact]
    public void SaveAttendance_stores_the_date_as_iso_text()
    {
        _repo.SaveAttendance(new() { TestData.Record(_studentId, _courseId, Day1, "Present") });

        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Attendance WHERE AttendanceDate='2026-03-02';"));
    }

    [Fact]
    public void Absence_count_only_includes_absences_of_that_student_in_that_course()
    {
        RecordAbsences(_studentId, _courseId, 2);
        RecordAbsences(_otherStudentId, _courseId, 1);
        RecordAbsences(_studentId, _otherCourseId, 1);
        _repo.SaveAttendance(new() { TestData.Record(_studentId, _courseId, Day1.AddDays(10), "Excused") });
        _repo.SaveAttendance(new() { TestData.Record(_studentId, _courseId, Day1.AddDays(11), "Present") });

        Assert.Equal(2, _repo.GetAbsenceCountByStudentAndCourse(_studentId, _courseId));
    }

    [Fact]
    public void SaveAttendance_with_empty_list_does_nothing()
    {
        _repo.SaveAttendance(new());

        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }
}
