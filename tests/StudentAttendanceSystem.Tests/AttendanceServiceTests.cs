using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Attendance use cases from loading a lesson to notifications, against a temporary database
/// and a fake notification sender (no message boxes).
/// </summary>
public class AttendanceServiceTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 4, 6);

    private readonly TestDatabase _db = new();
    private readonly FakeNotificationSender _sender = new();
    private readonly AttendanceService _service;
    private readonly Course _course;
    private readonly int[] _students;

    public AttendanceServiceTests()
    {
        _service = TestData.CreateAttendanceService(_sender);

        int courseId = TestData.AddCourse("SE300", "Software Testing");
        _course = new CourseRepository().GetAll().Single(c => c.CourseID == courseId);
        _students = new[] { "S1", "S2", "S3", "S4" }.Select(n => TestData.AddStudent(n)).ToArray();
        TestData.Enroll(courseId, _students);
        TestData.AddStudent("NOT-ENROLLED");     // must never appear on the sheet
    }

    public void Dispose() => _db.Dispose();

    private AttendanceSheet SheetWithAbsent(params int[] absentIds)
    {
        var sheet = _service.LoadSheet(_course, Day);
        foreach (var e in sheet.Entries)
            e.Status = absentIds.Contains(e.StudentID) ? AttendanceStatus.Absent : AttendanceStatus.Present;
        return sheet;
    }

    [Fact]
    public void Constructor_requires_all_dependencies()
    {
        var enrollments = new EnrollmentRepository();
        var attendance = new AttendanceRepository();
        var log = new NotificationOutboxRepository();

        Assert.Throws<ArgumentNullException>(() => new AttendanceService(null!, attendance, log, _sender, TestAccess.FakeAdmin()));
        Assert.Throws<ArgumentNullException>(() => new AttendanceService(enrollments, null!, log, _sender, TestAccess.FakeAdmin()));
        Assert.Throws<ArgumentNullException>(() => new AttendanceService(enrollments, attendance, null!, _sender, TestAccess.FakeAdmin()));
        Assert.Throws<ArgumentNullException>(() => new AttendanceService(enrollments, attendance, log, null!, TestAccess.FakeAdmin()));
    }

    [Fact]
    public void Absent_present_absent_on_the_same_day_sends_one_sms()
    {
        _service.Save(SheetWithAbsent(_students[0]));
        _service.Save(SheetWithAbsent());                 // corrected to Present
        var result = _service.Save(SheetWithAbsent(_students[0]));   // Absent again

        Assert.Equal(0, result.StudentsNotified);
        Assert.Single(_sender.Notices);
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Notifications WHERE Kind='StudentAbsence';"));
    }

    [Fact]
    public void An_absence_on_another_day_is_notified_again()
    {
        _service.Save(SheetWithAbsent(_students[0]));

        var nextDay = _service.LoadSheet(_course, Day.AddDays(7));
        nextDay.Entries.Single(e => e.StudentID == _students[0]).Status = AttendanceStatus.Absent;
        _service.Save(nextDay);

        Assert.Equal(2, _sender.Notices.Count);
        Assert.Equal(AbsencePolicy.BuildStudentMessage(2), _sender.Notices[1].Message);
    }

    [Fact]
    public void Instructor_is_alerted_at_most_once_per_lesson()
    {
        _service.Save(SheetWithAbsent(_students[0], _students[1], _students[2]));
        var result = _service.Save(SheetWithAbsent(_students[0], _students[1], _students[2], _students[3]));

        Assert.False(result.InstructorAlerted);
        Assert.Single(_sender.Alerts);
        Assert.Equal(1, result.StudentsNotified);          // the 4th student still gets their SMS
    }

    [Fact]
    public void Deleting_a_notified_student_also_removes_their_notification_log()
    {
        _service.Save(SheetWithAbsent(_students[0]));

        Assert.Equal(1, new StudentRepository().Delete(_students[0]));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Notifications WHERE Kind='StudentAbsence';"));
    }

    [Fact]
    public void New_lesson_lists_every_enrolled_student_as_present()
    {
        var sheet = _service.LoadSheet(_course, Day.AddHours(15));

        Assert.Equal(Day, sheet.Date);                 // time of day is dropped
        Assert.Equal(0, sheet.SavedRecordCount);
        Assert.Equal(4, sheet.Entries.Count);
        Assert.All(sheet.Entries, e => Assert.Equal(AttendanceStatus.Present, e.Status));
    }

    [Fact]
    public void Saved_lesson_is_loaded_with_its_saved_statuses()
    {
        _service.Save(SheetWithAbsent(_students[1]));

        var sheet = _service.LoadSheet(_course, Day);

        Assert.Equal(4, sheet.SavedRecordCount);
        Assert.Equal(AttendanceStatus.Absent, sheet.Entries.Single(e => e.StudentID == _students[1]).Status);
    }

    [Fact]
    public void Cleared_status_is_saved_as_present()
    {
        var sheet = _service.LoadSheet(_course, Day);
        sheet.Entries[0].Status = null;

        _service.Save(sheet);

        Assert.Equal(4, _db.Scalar("SELECT COUNT(*) FROM Attendance WHERE Status='Present';"));
    }

    [Fact]
    public void Each_new_absence_gets_one_sms_with_remaining_rights()
    {
        var result = _service.Save(SheetWithAbsent(_students[0], _students[2]));

        Assert.Equal((4, false, 2), (result.SavedRecords, result.InstructorAlerted, result.StudentsNotified));
        Assert.Equal(_sender.Notices, result.Notices);                 // the result lists exactly what was sent
        Assert.All(result.Notices, n => Assert.Equal(1, n.Absences));
        Assert.Equal(new[] { "S1", "S3" }, _sender.Notices.Select(n => n.StudentNumber).OrderBy(n => n));
        Assert.All(_sender.Notices, n => Assert.Equal(AbsencePolicy.BuildStudentMessage(1), n.Message));
        Assert.Empty(_sender.Alerts);
    }

    [Fact]
    public void Instructor_is_alerted_once_when_three_students_are_absent()
    {
        var result = _service.Save(SheetWithAbsent(_students[0], _students[1], _students[2]));

        Assert.True(result.InstructorAlerted);
        Assert.Equal(new InstructorAlert("Software Testing", Day, 3), Assert.Single(_sender.Alerts));
        Assert.Equal(_sender.Alerts[0], result.InstructorAlert);
    }

    [Fact]
    public void Saving_the_same_lesson_again_sends_nothing()
    {
        _service.Save(SheetWithAbsent(_students[0], _students[1], _students[2]));
        _sender.Alerts.Clear();
        _sender.Notices.Clear();

        var result = _service.Save(SheetWithAbsent(_students[0], _students[1], _students[2]));

        Assert.False(result.InstructorAlerted);
        Assert.Equal(0, result.StudentsNotified);
        Assert.Empty(_sender.Alerts);
        Assert.Empty(_sender.Notices);
        Assert.Equal(4, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));   // updated, not duplicated
    }

    [Fact]
    public void History_contains_the_saved_lesson()
    {
        _service.Save(SheetWithAbsent(_students[3]));

        var history = _service.GetHistory(_course.CourseID, Day.AddHours(9));

        Assert.Equal(4, history.Count);
        Assert.Single(history, h => h.Status == AttendanceStatus.Absent);
    }

    // Regression (audit O4): the service accepted any text as a status; it was saved and
    // counted as neither present nor absent.
    [Theory]
    [InlineData("Late")]
    [InlineData("present")]
    [InlineData("")]
    public void A_status_other_than_present_absent_or_excused_is_refused_and_nothing_is_saved(string status)
    {
        var sheet = SheetWithAbsent(_students[0]);
        sheet.Entries[1].Status = status;

        Assert.Throws<ArgumentException>(() => _service.Save(sheet));

        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Outbox;"));
        Assert.Empty(_sender.Notices);
    }

    // Absence rule: 3 absences are allowed, the 4th one means the student fails.
    [Theory]
    [InlineData(0, 3, false)]
    [InlineData(1, 2, false)]
    [InlineData(2, 1, false)]
    [InlineData(3, 0, false)]
    [InlineData(4, -1, true)]
    public void Absence_rule_allows_three_absences(int absences, int expectedRemaining, bool expectedFailed)
    {
        var repo = new AttendanceRepository();
        for (int i = 0; i < absences; i++)
            repo.SaveAttendance(new() { TestData.Record(_students[0], _course.CourseID, Day.AddDays(i), AttendanceStatus.Absent) });

        Assert.Equal(expectedRemaining, _service.GetRemainingAbsenceRight(_students[0], _course.CourseID));
        Assert.Equal(expectedFailed, _service.IsFailedDueToAbsenteeism(_students[0], _course.CourseID));
    }
}
