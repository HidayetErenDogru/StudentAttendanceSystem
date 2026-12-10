using StudentAttendanceSystem.Repositories;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class AttendanceUpsertTests : IDisposable
{
    private static readonly DateTime Day1 = new(2026, 3, 2);

    private readonly TestDatabase _db = new();
    private readonly AttendanceRepository _repo = new();
    private readonly int _studentA;
    private readonly int _studentB;
    private readonly int _courseX;
    private readonly int _courseY;

    public AttendanceUpsertTests()
    {
        _studentA = TestData.AddStudent("1001");
        _studentB = TestData.AddStudent("1002");
        _courseX = TestData.AddCourse("X1");
        _courseY = TestData.AddCourse("Y1");
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Saving_again_updates_the_existing_record()
    {
        _repo.SaveAttendance(new() { TestData.Record(_studentA, _courseX, Day1, "Absent") });

        _repo.SaveAttendance(new() { TestData.Record(_studentA, _courseX, Day1, "Present") });

        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Attendance WHERE Status='Present';"));
    }

    [Fact]
    public void Correcting_an_absence_lowers_the_absence_count()
    {
        _repo.SaveAttendance(new() { TestData.Record(_studentA, _courseX, Day1, "Absent") });
        Assert.Equal(1, _repo.GetAbsenceCountByStudentAndCourse(_studentA, _courseX));

        _repo.SaveAttendance(new() { TestData.Record(_studentA, _courseX, Day1, "Excused") });

        Assert.Equal(0, _repo.GetAbsenceCountByStudentAndCourse(_studentA, _courseX));
    }

    [Fact]
    public void GetStatusesByCourseAndDate_returns_only_that_course_and_day()
    {
        _repo.SaveAttendance(new()
        {
            TestData.Record(_studentA, _courseX, Day1, "Absent"),
            TestData.Record(_studentB, _courseX, Day1, "Excused"),
            TestData.Record(_studentA, _courseX, Day1.AddDays(1), "Present"),
            TestData.Record(_studentA, _courseY, Day1, "Present"),
        });

        var statuses = _repo.GetStatusesByCourseAndDate(_courseX, Day1);

        Assert.Equal(2, statuses.Count);
        Assert.Equal("Absent", statuses[_studentA]);
        Assert.Equal("Excused", statuses[_studentB]);
    }

    [Fact]
    public void GetStatusesByCourseAndDate_ignores_the_time_of_day()
    {
        _repo.SaveAttendance(new() { TestData.Record(_studentA, _courseX, Day1, "Absent") });

        var statuses = _repo.GetStatusesByCourseAndDate(_courseX, Day1.AddHours(17).AddMinutes(45));

        Assert.Equal("Absent", statuses[_studentA]);
    }

    [Fact]
    public void GetStatusesByCourseAndDate_is_empty_when_nothing_was_saved()
    {
        Assert.Empty(_repo.GetStatusesByCourseAndDate(_courseX, Day1));
    }
}
