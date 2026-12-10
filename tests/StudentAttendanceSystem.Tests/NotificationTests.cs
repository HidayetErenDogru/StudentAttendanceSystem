using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class AbsencePolicyTests
{
    // The SMS texts (English since Phase 6); the tests pin them so they do not change by accident.
    [Theory]
    [InlineData(0, "You have 3 absences left in this course.")]
    [InlineData(1, "You have 2 absences left in this course.")]
    [InlineData(2, "You have 1 absence left in this course.")]
    [InlineData(3, "WARNING: You have no absences left. One more absence means you fail the course.")]
    [InlineData(4, "You have exceeded the absence limit and have failed the course.")]
    [InlineData(5, "You have exceeded the absence limit and have failed the course.")]
    public void BuildStudentMessage_matches_the_absence_rule(int absences, string expected)
    {
        Assert.Equal(expected, AbsencePolicy.BuildStudentMessage(absences));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void Fourth_absence_fails_the_student(int absences, bool failed)
    {
        Assert.Equal(failed, AbsencePolicy.IsFailed(absences));
    }
}

public class AbsenceNotificationPlannerTests
{
    private static AttendanceChange Change(int id, string? before, string after) => new(id, 1, before, after);

    [Theory]
    [InlineData(null, AttendanceStatus.Absent, true)]               // first record, absent
    [InlineData(AttendanceStatus.Present, AttendanceStatus.Absent, true)]
    [InlineData(AttendanceStatus.Excused, AttendanceStatus.Absent, true)]
    [InlineData(AttendanceStatus.Absent, AttendanceStatus.Absent, false)] // re-save: no duplicate SMS
    [InlineData(AttendanceStatus.Absent, AttendanceStatus.Present, false)]
    [InlineData(null, AttendanceStatus.Present, false)]
    [InlineData(null, AttendanceStatus.Excused, false)]
    public void Student_is_notified_only_for_a_new_absence(string? before, string after, bool notified)
    {
        var result = AbsenceNotificationPlanner.StudentsToNotify(new[] { Change(7, before, after) });

        Assert.Equal(notified, result.Contains(7));
    }

    [Fact]
    public void Instructor_is_alerted_when_a_save_reaches_the_threshold()
    {
        var changes = new[]
        {
            Change(1, null, AttendanceStatus.Absent),
            Change(2, null, AttendanceStatus.Absent),
            Change(3, null, AttendanceStatus.Absent),
            Change(4, null, AttendanceStatus.Present),
        };

        Assert.True(AbsenceNotificationPlanner.ShouldAlertInstructor(changes));
        Assert.Equal(3, AbsenceNotificationPlanner.AbsentCount(changes));
    }

    [Fact]
    public void Instructor_is_not_alerted_below_the_threshold()
    {
        var changes = new[]
        {
            Change(1, null, AttendanceStatus.Absent),
            Change(2, null, AttendanceStatus.Absent),
            Change(3, null, AttendanceStatus.Excused),
        };

        Assert.False(AbsenceNotificationPlanner.ShouldAlertInstructor(changes));
    }

    [Fact]
    public void Resaving_unchanged_attendance_does_not_repeat_the_instructor_alert()
    {
        var changes = new[]
        {
            Change(1, AttendanceStatus.Absent, AttendanceStatus.Absent),
            Change(2, AttendanceStatus.Absent, AttendanceStatus.Absent),
            Change(3, AttendanceStatus.Absent, AttendanceStatus.Absent),
        };

        Assert.False(AbsenceNotificationPlanner.ShouldAlertInstructor(changes));
        Assert.Empty(AbsenceNotificationPlanner.StudentsToNotify(changes));
    }

    [Fact]
    public void A_new_absence_on_an_already_alerted_lesson_alerts_again_with_the_new_total()
    {
        var changes = new[]
        {
            Change(1, AttendanceStatus.Absent, AttendanceStatus.Absent),
            Change(2, AttendanceStatus.Absent, AttendanceStatus.Absent),
            Change(3, AttendanceStatus.Absent, AttendanceStatus.Absent),
            Change(4, AttendanceStatus.Present, AttendanceStatus.Absent),
        };

        Assert.True(AbsenceNotificationPlanner.ShouldAlertInstructor(changes));
        Assert.Equal(4, AbsenceNotificationPlanner.AbsentCount(changes));
        Assert.Equal(new[] { 4 }, AbsenceNotificationPlanner.StudentsToNotify(changes));
    }
}

public class SaveAttendanceChangeTests : IDisposable
{
    private static readonly DateTime Day1 = new(2026, 3, 2);

    private readonly TestDatabase _db = new();
    private readonly AttendanceRepository _repo = new();
    private readonly int _studentA;
    private readonly int _studentB;
    private readonly int _course;

    public SaveAttendanceChangeTests()
    {
        _studentA = TestData.AddStudent("1001");
        _studentB = TestData.AddStudent("1002");
        _course = TestData.AddCourse("X1");
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void First_save_reports_no_previous_status()
    {
        var changes = _repo.SaveAttendance(new() { TestData.Record(_studentA, _course, Day1, "Absent") });

        var c = Assert.Single(changes);
        Assert.Null(c.PreviousStatus);
        Assert.Equal("Absent", c.NewStatus);
        Assert.True(c.IsNewAbsence);
    }

    [Fact]
    public void Second_save_reports_the_previous_status()
    {
        _repo.SaveAttendance(new() { TestData.Record(_studentA, _course, Day1, "Absent") });

        var changes = _repo.SaveAttendance(new() { TestData.Record(_studentA, _course, Day1, "Absent") });

        var c = Assert.Single(changes);
        Assert.Equal("Absent", c.PreviousStatus);
        Assert.False(c.IsNewAbsence);
    }

    [Fact]
    public void Resaving_the_same_lesson_produces_no_notifications()
    {
        var lesson = new List<AttendanceRecord>
        {
            TestData.Record(_studentA, _course, Day1, "Absent"),
            TestData.Record(_studentB, _course, Day1, "Present"),
        };

        var first = _repo.SaveAttendance(lesson);
        var second = _repo.SaveAttendance(lesson);

        Assert.Equal(new[] { _studentA }, AbsenceNotificationPlanner.StudentsToNotify(first));
        Assert.Empty(AbsenceNotificationPlanner.StudentsToNotify(second));
    }

    [Fact]
    public void GetAbsenceCountsByCourse_returns_totals_per_student()
    {
        _repo.SaveAttendance(new()
        {
            TestData.Record(_studentA, _course, Day1, "Absent"),
            TestData.Record(_studentA, _course, Day1.AddDays(1), "Absent"),
            TestData.Record(_studentA, _course, Day1.AddDays(2), "Excused"),
            TestData.Record(_studentB, _course, Day1, "Present"),
        });

        var counts = _repo.GetAbsenceCountsByCourse(_course);

        Assert.Equal(2, counts[_studentA]);
        Assert.False(counts.ContainsKey(_studentB));
    }
}
