using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Attendance and notification scenarios through AttendanceService and a temporary database:
/// atomic saves, independence of courses and days, Excused, thresholds over several saves and dates.
/// </summary>
public class AttendanceScenarioTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 10, 5);

    private readonly TestDatabase _db = new();
    private readonly FakeNotificationSender _sender = new();
    private readonly AttendanceService _service;

    public AttendanceScenarioTests() => _service = TestData.CreateAttendanceService(_sender);

    public void Dispose() => _db.Dispose();

    private Course NewCourse(string code, params int[] students)
    {
        int id = TestData.AddCourse(code, "Course " + code);
        TestData.Enroll(id, students);
        return new CourseRepository().GetAll().Single(c => c.CourseID == id);
    }

    private int[] NewStudents(int count, string prefix = "S") =>
        Enumerable.Range(1, count).Select(i => TestData.AddStudent($"{prefix}{i}")).ToArray();

    private AttendanceSaveResult Save(Course course, DateTime day, IDictionary<int, string> statuses)
    {
        var sheet = _service.LoadSheet(course, day);
        foreach (var e in sheet.Entries)
            e.Status = statuses.TryGetValue(e.StudentID, out var s) ? s : AttendanceStatus.Present;
        return _service.Save(sheet);
    }

    private AttendanceSaveResult Absent(Course course, DateTime day, params int[] ids) =>
        Save(course, day, ids.ToDictionary(id => id, _ => AttendanceStatus.Absent));

    // ---- atomic save --------------------------------------------------------------

    [Fact]
    public void Save_fails_as_a_whole_if_a_student_was_deleted_after_loading()
    {
        var ids = NewStudents(3);
        var course = NewCourse("C", ids);
        var sheet = _service.LoadSheet(course, Day);
        foreach (var e in sheet.Entries) e.Status = AttendanceStatus.Absent;

        new StudentRepository().Delete(ids[1]);    // e.g. deleted in another window meanwhile

        Assert.ThrowsAny<Exception>(() => _service.Save(sheet));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
        Assert.Empty(_sender.Notices);
        Assert.Empty(_sender.Alerts);
    }

    [Fact]
    public void Save_fails_if_the_course_was_deleted_after_loading()
    {
        var course = NewCourse("C", NewStudents(1));
        var sheet = _service.LoadSheet(course, Day);
        new CourseRepository().Delete(course.CourseID);

        Assert.ThrowsAny<Exception>(() => _service.Save(sheet));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }

    [Fact]
    public void Saving_a_course_without_students_saves_and_sends_nothing()
    {
        var course = NewCourse("C");

        var result = _service.Save(_service.LoadSheet(course, Day));

        Assert.Equal((0, false, 0), (result.SavedRecords, result.InstructorAlerted, result.StudentsNotified));
        Assert.False(result.HasNotifications);
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }

    // ---- independence of courses and days ----------------------------------------

    [Fact]
    public void Same_student_absent_in_two_courses_on_the_same_day_gets_two_sms()
    {
        var ids = NewStudents(1);
        var a = NewCourse("A", ids);
        var b = NewCourse("B", ids);

        Absent(a, Day, ids[0]);
        Absent(b, Day, ids[0]);

        Assert.Equal(2, _sender.Notices.Count);
        Assert.All(_sender.Notices, n => Assert.Equal(AbsencePolicy.BuildStudentMessage(1), n.Message));   // counted per course
    }

    [Fact]
    public void Instructor_alerts_are_per_course_and_per_day()
    {
        var ids = NewStudents(3);
        var a = NewCourse("A", ids);
        var b = NewCourse("B", ids);

        Absent(a, Day, ids);
        Absent(b, Day, ids);
        Absent(a, Day.AddDays(1), ids);

        Assert.Equal(
            new[] { ("Course A", Day), ("Course B", Day), ("Course A", Day.AddDays(1)) },
            _sender.Alerts.Select(x => (x.CourseName, x.Date)));
    }

    [Fact]
    public void Saving_one_lesson_does_not_change_another_lesson()
    {
        var ids = NewStudents(2);
        var course = NewCourse("C", ids);
        Absent(course, Day, ids[0]);

        Absent(course, Day.AddDays(1), ids[1]);

        Assert.Equal(AttendanceStatus.Absent, _service.LoadSheet(course, Day).Entries.Single(e => e.StudentID == ids[0]).Status);
        Assert.Equal(AttendanceStatus.Present, _service.LoadSheet(course, Day).Entries.Single(e => e.StudentID == ids[1]).Status);
    }

    // ---- Excused and the absence rule ---------------------------------------------

    [Fact]
    public void Excused_sends_no_sms_and_does_not_count_as_an_absence()
    {
        var ids = NewStudents(1);
        var course = NewCourse("C", ids);

        Save(course, Day, new Dictionary<int, string> { [ids[0]] = AttendanceStatus.Excused });

        Assert.Empty(_sender.Notices);
        Assert.Equal(3, _service.GetRemainingAbsenceRight(ids[0], course.CourseID));
    }

    [Fact]
    public void Changing_an_absence_to_excused_gives_the_right_back()
    {
        var ids = NewStudents(1);
        var course = NewCourse("C", ids);
        Absent(course, Day, ids[0]);
        Assert.Equal(2, _service.GetRemainingAbsenceRight(ids[0], course.CourseID));

        Save(course, Day, new Dictionary<int, string> { [ids[0]] = AttendanceStatus.Excused });

        Assert.Equal(3, _service.GetRemainingAbsenceRight(ids[0], course.CourseID));
    }

    [Fact]
    public void Sms_text_follows_the_absence_count_across_lessons_until_the_student_fails()
    {
        var ids = NewStudents(1);
        var course = NewCourse("C", ids);

        for (int week = 0; week < 5; week++)
            Absent(course, Day.AddDays(7 * week), ids[0]);

        Assert.Equal(
            Enumerable.Range(1, 5).Select(AbsencePolicy.BuildStudentMessage),
            _sender.Notices.Select(n => n.Message));
        Assert.True(_service.IsFailedDueToAbsenteeism(ids[0], course.CourseID));
        Assert.Equal(-2, _service.GetRemainingAbsenceRight(ids[0], course.CourseID));
    }

    [Fact]
    public void Instructor_alert_comes_when_a_later_save_reaches_the_threshold()
    {
        var ids = NewStudents(3);
        var course = NewCourse("C", ids);

        Assert.False(Absent(course, Day, ids[0], ids[1]).InstructorAlerted);        // 2: below threshold
        var third = Absent(course, Day, ids[0], ids[1], ids[2]);                    // 3: reached

        Assert.True(third.InstructorAlerted);
        Assert.Equal(3, Assert.Single(_sender.Alerts).AbsentCount);
    }

    [Fact]
    public void Lowering_absences_below_the_threshold_and_raising_again_does_not_alert_twice()
    {
        var ids = NewStudents(3);
        var course = NewCourse("C", ids);

        Absent(course, Day, ids);
        Absent(course, Day, ids[0]);
        Absent(course, Day, ids);

        Assert.Single(_sender.Alerts);
    }

    // ---- dates --------------------------------------------------------------------

    [Theory]
    [InlineData(2024, 2, 29)]   // leap day
    [InlineData(2025, 12, 31)]  // end of year
    [InlineData(2026, 1, 1)]    // start of year
    public void Boundary_dates_are_saved_and_loaded_as_the_same_lesson(int y, int m, int d)
    {
        var ids = NewStudents(1);
        var course = NewCourse("C", ids);
        var date = new DateTime(y, m, d);

        Absent(course, date, ids[0]);

        Assert.Equal(1, _db.Scalar($"SELECT COUNT(*) FROM Attendance WHERE AttendanceDate = '{date:yyyy-MM-dd}';"));
        Assert.Equal(1, _service.LoadSheet(course, date.AddHours(23).AddMinutes(59).AddSeconds(59)).SavedRecordCount);
        Assert.Equal(0, _service.LoadSheet(course, date.AddDays(1)).SavedRecordCount);
    }

    [Fact]
    public void A_late_evening_save_belongs_to_the_same_day_as_a_morning_save()
    {
        var ids = NewStudents(1);
        var course = NewCourse("C", ids);

        Absent(course, Day.AddHours(8), ids[0]);
        Absent(course, Day.AddHours(23).AddMinutes(59), ids[0]);

        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
        Assert.Single(_sender.Notices);
    }

    [Fact]
    public void History_without_a_date_filter_lists_every_day_newest_first()
    {
        var ids = NewStudents(1);
        var course = NewCourse("C", ids);
        foreach (int offset in new[] { 0, 14, 7 })
            Absent(course, Day.AddDays(offset), ids[0]);

        Assert.Equal(
            new[] { "2026-10-19", "2026-10-12", "2026-10-05" },
            _service.GetHistory(course.CourseID, null).Select(h => h.AttendanceDate));
    }

    [Fact]
    public void Load_and_save_reject_a_missing_course_or_sheet()
    {
        Assert.Throws<ArgumentNullException>(() => _service.LoadSheet(null!, Day));
        Assert.Throws<ArgumentNullException>(() => _service.Save(null!));
    }
}
