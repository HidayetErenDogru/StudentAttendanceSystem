using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class StatusColorsTests
{
    [Fact]
    public void Absent_rows_are_highlighted_red()
    {
        var colors = StatusColors.For(AttendanceStatus.Absent);

        Assert.NotNull(colors);
        Assert.Equal(StatusColors.AbsentBack, colors!.Value.Back);
    }

    [Fact]
    public void Excused_rows_are_highlighted_amber()
    {
        Assert.Equal(StatusColors.ExcusedBack, StatusColors.For(AttendanceStatus.Excused)!.Value.Back);
    }

    [Theory]
    [InlineData(AttendanceStatus.Present)]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Unknown")]
    public void Other_rows_keep_default_colors(string? status)
    {
        Assert.Null(StatusColors.For(status));
    }
}

public class AttendanceHistoryTests : IDisposable
{
    private static readonly DateTime Day1 = new(2026, 3, 2);
    private static readonly DateTime Day2 = new(2026, 3, 3);

    private readonly TestDatabase _db = new();
    private readonly AttendanceRepository _repo = new();
    private readonly int _studentA;
    private readonly int _studentB;
    private readonly int _courseX;
    private readonly int _courseY;

    public AttendanceHistoryTests()
    {
        _studentA = TestData.AddStudent("1001", "Beta");
        _studentB = TestData.AddStudent("1002", "Alpha");
        _courseX = TestData.AddCourse("X1", "Course X");
        _courseY = TestData.AddCourse("Y1", "Course Y");

        _repo.SaveAttendance(new()
        {
            TestData.Record(_studentA, _courseX, Day1, "Absent"),
            TestData.Record(_studentB, _courseX, Day1, "Present"),
            TestData.Record(_studentA, _courseX, Day2, "Excused"),
            TestData.Record(_studentA, _courseY, Day1, "Present"),
        });
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void History_returns_only_the_selected_course_newest_first_then_by_name()
    {
        var rows = _repo.GetHistory(_courseX, null);

        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal("Course X", r.CourseName));
        Assert.Equal(new[] { "2026-03-03", "2026-03-02", "2026-03-02" }, rows.Select(r => r.AttendanceDate));
        Assert.Equal(new[] { "Beta", "Alpha", "Beta" }, rows.Select(r => r.FullName));
    }

    [Fact]
    public void History_can_be_filtered_by_day()
    {
        var rows = _repo.GetHistory(_courseX, Day1.AddHours(9));

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("2026-03-02", r.AttendanceDate));
    }

    [Fact]
    public void History_tolerates_a_student_without_a_number()
    {
        // Older databases may contain NULL student numbers; this used to crash the screen.
        _db.Execute($"UPDATE Students SET StudentNumber = NULL WHERE StudentID = {_studentA};");

        var rows = _repo.GetHistory(_courseX, null);

        Assert.Contains(rows, r => r.FullName == "Beta" && r.StudentNumber == "");
    }
}
