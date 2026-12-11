using StudentAttendanceSystem.Forms;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// One end-to-end reproduction per bug found in the analysis, run through the services against a
/// temporary database exactly as the screens use them. Run a single bug's test with
/// <c>dotnet test --filter Bug=H3</c>. UI-only bugs (H5, H10, H12, H13) are checked manually.
/// </summary>
public class RegressionTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 3, 9);

    private readonly TestDatabase _db = new();
    private readonly FakeNotificationSender _sender = new();
    private readonly StudentService _students = new(new StudentRepository(), TestAccess.DatabaseAdmin());
    private readonly CourseService _courses = new(new CourseRepository(), TestAccess.DatabaseAdmin());
    private readonly EnrollmentService _enrollments = new(new EnrollmentRepository(), new StudentRepository(), TestAccess.DatabaseAdmin());
    private readonly AttendanceService _attendance;

    public RegressionTests() => _attendance = TestData.CreateAttendanceService(_sender);

    public void Dispose() => _db.Dispose();

    private Course AddCourse(string name)
    {
        Assert.True(_courses.Add(new Course { CourseName = name }).Succeeded);
        return _courses.GetAll().Single(c => c.CourseName == name);
    }

    private int AddStudent(string number, string name = "Student")
    {
        Assert.True(_students.Add(new Student { StudentNumber = number, FullName = name }).Succeeded);
        return _students.GetAll().Single(s => s.StudentNumber == number).StudentID;
    }

    private Course CourseWithStudents(int count)
    {
        var course = AddCourse("Course");
        var ids = Enumerable.Range(1, count).Select(i => AddStudent($"N{i}", $"Student {i}")).ToArray();
        _enrollments.Save(course.CourseID, ids);
        return course;
    }

    private void Mark(Course course, DateTime day, params int[] absentIndexes)
    {
        var sheet = _attendance.LoadSheet(course, day);
        for (int i = 0; i < sheet.Entries.Count; i++)
            sheet.Entries[i].Status = absentIndexes.Contains(i) ? AttendanceStatus.Absent : AttendanceStatus.Present;
        _attendance.Save(sheet);
    }

    [Fact, Trait("Bug", "H1")]
    public void H1_sms_text_keeps_turkish_characters()
    {
        // The SMS text is English since Phase 6; names with Turkish letters must still come through unchanged.
        var course = AddCourse("Course");
        _enrollments.Save(course.CourseID, new[] { AddStudent("Ş-1", "İrem Çağlar Öğüt") });
        Mark(course, Day, 0);

        string text = NotificationText.StudentNotice(Assert.Single(_sender.Notices));

        Assert.Equal("SMS to Ş-1 (İrem Çağlar Öğüt): You have 2 absences left in this course.", text);
    }

    [Fact, Trait("Bug", "H2")]
    public void H2_only_absent_and_excused_rows_are_coloured_in_history()
    {
        var course = CourseWithStudents(3);
        var sheet = _attendance.LoadSheet(course, Day);
        sheet.Entries[0].Status = AttendanceStatus.Absent;
        sheet.Entries[1].Status = AttendanceStatus.Excused;
        _attendance.Save(sheet);

        var colours = _attendance.GetHistory(course.CourseID, Day).ToDictionary(h => h.FullName, h => StatusColors.For(h.Status));

        Assert.Equal(StatusColors.AbsentBack, colours["Student 1"]!.Value.Back);
        Assert.Equal(StatusColors.ExcusedBack, colours["Student 2"]!.Value.Back);
        Assert.Null(colours["Student 3"]);
    }

    [Fact, Trait("Bug", "H3")]
    public void H3_wrong_attendance_can_be_corrected_and_is_shown_when_reloaded()
    {
        var course = CourseWithStudents(2);
        Mark(course, Day, 0);
        Mark(course, Day, 1);            // correction: the other student was the absent one

        var reloaded = _attendance.LoadSheet(course, Day);

        Assert.Equal(new[] { AttendanceStatus.Present, AttendanceStatus.Absent }, reloaded.Entries.Select(e => e.Status));
        Assert.Equal(2, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }

    [Fact, Trait("Bug", "H4")]
    public void H4_saving_twice_does_not_repeat_sms_or_instructor_alert()
    {
        var course = CourseWithStudents(3);
        Mark(course, Day, 0, 1, 2);
        Mark(course, Day, 0, 1, 2);

        Assert.Equal(3, _sender.Notices.Count);
        Assert.Single(_sender.Alerts);
    }

    [Fact, Trait("Bug", "H4")]
    public void H4_absent_present_absent_on_the_same_day_sends_one_sms()
    {
        var course = CourseWithStudents(1);
        Mark(course, Day, 0);
        Mark(course, Day);
        Mark(course, Day, 0);

        Assert.Single(_sender.Notices);
    }

    [Fact, Trait("Bug", "H6")]
    public void H6_attendance_sheet_lists_only_the_course_students()
    {
        var math = AddCourse("Math");
        var art = AddCourse("Art");
        int ali = AddStudent("1", "Ali"), banu = AddStudent("2", "Banu");
        _enrollments.Save(math.CourseID, new[] { ali });
        _enrollments.Save(art.CourseID, new[] { banu });

        Assert.Equal(new[] { "Ali" }, _attendance.LoadSheet(math, Day).Entries.Select(e => e.FullName));
        Assert.Equal(new[] { "Banu" }, _attendance.LoadSheet(art, Day).Entries.Select(e => e.FullName));
    }

    [Fact, Trait("Bug", "H7")]
    public void H7_deleting_a_student_leaves_no_orphan_rows()
    {
        var course = CourseWithStudents(2);
        Mark(course, Day, 0, 1);
        int first = _students.GetAll().Single(s => s.StudentNumber == "N1").StudentID;

        Assert.Equal(1, _students.CountAttendanceRecords(first));
        Assert.True(_students.Delete(first).Succeeded);

        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM pragma_foreign_key_check;"));
        Assert.Single(_attendance.GetHistory(course.CourseID, null));
    }

    [Fact, Trait("Bug", "H8")]
    public void H8_student_number_is_required_and_cannot_be_duplicated_even_with_spaces()
    {
        AddStudent("2025001");

        Assert.Equal(ResultStatus.ValidationFailed, _students.Add(new Student { StudentNumber = "  ", FullName = "X" }).Status);
        Assert.Equal(ResultStatus.Duplicate, _students.Add(new Student { StudentNumber = " 2025001 ", FullName = "Y" }).Status);
        Assert.Single(_students.GetAll());
    }

    [Fact, Trait("Bug", "H9")]
    public void H9_update_validates_like_add()
    {
        int id = AddStudent("1", "Ali");

        var result = _students.Update(new Student { StudentID = id, StudentNumber = "1", FullName = "" });

        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Equal("Ali", _students.GetAll().Single().FullName);
    }

    [Fact, Trait("Bug", "H11")]
    public void H11_instructor_alert_contains_only_facts()
    {
        var course = CourseWithStudents(3);
        Mark(course, Day, 0, 1, 2);

        string text = NotificationText.InstructorAlert(Assert.Single(_sender.Alerts));

        Assert.Equal("Instructor alert: 3 students were absent from Course on Mon, 09 Mar 2026.", text);
        Assert.DoesNotContain("reason", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact, Trait("Bug", "O1")]
    public void O1_O2_history_reads_rows_with_missing_optional_values()
    {
        var course = CourseWithStudents(1);
        Mark(course, Day, 0);
        _db.Execute("UPDATE Students SET StudentNumber = NULL;");

        var row = Assert.Single(_attendance.GetHistory(course.CourseID, null));

        Assert.Equal("", row.StudentNumber);
        Assert.Equal("2026-03-09", row.AttendanceDate);
    }

    [Fact, Trait("Bug", "O3")]
    public void O3_dates_are_stored_the_same_under_any_culture()
    {
        var course = CourseWithStudents(1);
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "tr-TR", "th-TH", "ar-SA", "en-US" })
            {
                System.Globalization.CultureInfo.CurrentCulture = new(culture);
                Mark(course, Day, 0);
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Attendance WHERE AttendanceDate = '2026-03-09';"));
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }
}
