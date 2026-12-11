using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Student, course and enrollment use cases through the services and a temporary database:
/// boundary values, unusual input and what happens to related data.
/// </summary>
public class StudentCourseScenarioTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 2, 2);

    private readonly TestDatabase _db = new();
    private readonly StudentService _students = new(new StudentRepository(), TestAccess.DatabaseAdmin());
    private readonly CourseService _courses = new(new CourseRepository(), TestAccess.DatabaseAdmin());
    private readonly EnrollmentService _enrollments = new(new EnrollmentRepository(), new StudentRepository(), TestAccess.DatabaseAdmin());

    public void Dispose() => _db.Dispose();

    private Student AddStudent(string number, string name = "Name", string? phone = null)
    {
        Assert.True(_students.Add(new Student { StudentNumber = number, FullName = name, PhoneNumber = phone }).Succeeded);
        return _students.GetAll().Single(s => s.StudentNumber == number.Trim());
    }

    private Course AddCourse(string name)
    {
        Assert.True(_courses.Add(new Course { CourseName = name }).Succeeded);
        return _courses.GetAll().Single(c => c.CourseName == name.Trim());
    }

    // ---- input boundaries -------------------------------------------------------------

    [Theory]
    [InlineData("\t")]
    [InlineData("\r\n")]
    [InlineData("   ")]
    public void Whitespace_of_any_kind_counts_as_a_missing_value(string blank)
    {
        Assert.Equal(ResultStatus.ValidationFailed, _students.Add(new Student { StudentNumber = blank, FullName = "A" }).Status);
        Assert.Equal(ResultStatus.ValidationFailed, _students.Add(new Student { StudentNumber = "1", FullName = blank }).Status);
        Assert.Equal(ResultStatus.ValidationFailed, _courses.Add(new Course { CourseName = blank }).Status);
        Assert.Empty(_students.GetAll());
        Assert.Empty(_courses.GetAll());
    }

    [Fact]
    public void Turkish_characters_and_quotes_are_stored_exactly()
    {
        const string name = "Çağrı Işık-Öztürk O'Neil \"Ş\"";
        var student = AddStudent("İ-001", name);

        Assert.Equal(name, student.FullName);
        Assert.Equal("İ-001", student.StudentNumber);
    }

    [Fact]
    public void Sql_in_input_is_stored_as_text_and_never_executed()
    {
        const string attack = "x'); DROP TABLE Students; --";
        AddStudent("1", attack);
        AddCourse(attack);

        Assert.Equal(attack, _students.GetAll().Single().FullName);
        Assert.Equal(attack, _courses.GetAll().Single().CourseName);
        Assert.Equal(1, _db.Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name='Students';"));
    }

    [Fact]
    public void Very_long_values_are_stored_without_truncation()
    {
        string longName = new('a', 10_000);
        AddStudent("1", longName);

        Assert.Equal(10_000, _students.GetAll().Single().FullName.Length);
    }

    [Fact]
    public void Student_numbers_differing_only_in_letter_case_are_different_numbers()
    {
        // SQLite compares text case-sensitively by default; this documents the current rule.
        AddStudent("ab-1");
        Assert.True(_students.Add(new Student { StudentNumber = "AB-1", FullName = "Other" }).Succeeded);
    }

    // ---- updates --------------------------------------------------------------------

    [Fact]
    public void Updating_a_student_with_padded_same_number_is_not_a_duplicate()
    {
        var s = AddStudent("100", "Old");

        var result = _students.Update(new Student { StudentID = s.StudentID, StudentNumber = " 100 ", FullName = "New", Department = " " });

        Assert.True(result.Succeeded);
        var saved = _students.GetAll().Single();
        Assert.Equal(("100", "New", (string?)null), (saved.StudentNumber, saved.FullName, saved.Department));
    }

    [Fact]
    public void Updating_a_student_keeps_their_attendance_and_enrollments()
    {
        var s = AddStudent("100", "Old");
        var c = AddCourse("Course");
        _enrollments.Save(c.CourseID, new[] { s.StudentID });
        new AttendanceRepository().SaveAttendance(new() { TestData.Record(s.StudentID, c.CourseID, Day, AttendanceStatus.Absent) });

        _students.Update(new Student { StudentID = s.StudentID, StudentNumber = "200", FullName = "New" });

        Assert.Equal("200", Assert.Single(new AttendanceRepository().GetHistory(c.CourseID, null)).StudentNumber);
        Assert.True(_enrollments.GetOptions(c.CourseID).Single().Enrolled);
    }

    [Fact]
    public void Renaming_a_course_is_shown_in_its_history()
    {
        var s = AddStudent("1");
        var c = AddCourse("Old name");
        new AttendanceRepository().SaveAttendance(new() { TestData.Record(s.StudentID, c.CourseID, Day, AttendanceStatus.Present) });

        Assert.True(_courses.Update(new Course { CourseID = c.CourseID, CourseName = "New name" }).Succeeded);

        Assert.Equal("New name", Assert.Single(new AttendanceRepository().GetHistory(c.CourseID, null)).CourseName);
    }

    // ---- deletes ------------------------------------------------------------------

    [Fact]
    public void Deleting_a_course_removes_its_attendance_enrollments_and_notifications_only()
    {
        var s = AddStudent("1");
        var keep = AddCourse("Keep");
        var drop = AddCourse("Drop");
        foreach (var c in new[] { keep, drop })
        {
            _enrollments.Save(c.CourseID, new[] { s.StudentID });
            var sheet = TestData.CreateAttendanceService(new FakeNotificationSender()).LoadSheet(c, Day);
            sheet.Entries[0].Status = AttendanceStatus.Absent;
            TestData.CreateAttendanceService(new FakeNotificationSender()).Save(sheet);
        }

        Assert.Equal(1, _courses.CountAttendanceRecords(drop.CourseID));
        Assert.True(_courses.Delete(drop.CourseID).Succeeded);

        foreach (var table in new[] { "Attendance", "Enrollments", "Notifications" })
        {
            Assert.Equal(0, _db.Scalar($"SELECT COUNT(*) FROM {table} WHERE CourseID = {drop.CourseID};"));
            Assert.Equal(1, _db.Scalar($"SELECT COUNT(*) FROM {table} WHERE CourseID = {keep.CourseID};"));
        }
        Assert.Single(_students.GetAll());
    }

    [Fact]
    public void Deleting_twice_reports_not_found_the_second_time()
    {
        var s = AddStudent("1");
        var c = AddCourse("C");

        Assert.True(_students.Delete(s.StudentID).Succeeded);
        Assert.Equal(ResultStatus.NotFound, _students.Delete(s.StudentID).Status);
        Assert.True(_courses.Delete(c.CourseID).Succeeded);
        Assert.Equal(ResultStatus.NotFound, _courses.Delete(c.CourseID).Status);
    }

    [Fact]
    public void A_deleted_number_can_be_used_again()
    {
        var s = AddStudent("100");
        _students.Delete(s.StudentID);

        Assert.True(_students.Add(new Student { StudentNumber = "100", FullName = "Again" }).Succeeded);
    }

    // ---- enrollments --------------------------------------------------------------

    [Fact]
    public void New_student_is_not_enrolled_in_existing_courses()
    {
        var c = AddCourse("C");
        _enrollments.Save(c.CourseID, new[] { AddStudent("1").StudentID });

        AddStudent("2");

        Assert.Equal(new[] { true, false }, _enrollments.GetOptions(c.CourseID).OrderBy(o => o.Student.StudentNumber).Select(o => o.Enrolled));
    }

    [Fact]
    public void Saving_an_empty_enrollment_list_unenrolls_everybody()
    {
        var c = AddCourse("C");
        _enrollments.Save(c.CourseID, new[] { AddStudent("1").StudentID, AddStudent("2").StudentID });

        _enrollments.Save(c.CourseID, Array.Empty<int>());

        Assert.All(_enrollments.GetOptions(c.CourseID), o => Assert.False(o.Enrolled));
    }

    [Fact]
    public void Enrolling_in_a_deleted_course_fails()
    {
        var s = AddStudent("1");
        var c = AddCourse("C");
        _courses.Delete(c.CourseID);

        Assert.ThrowsAny<Exception>(() => _enrollments.Save(c.CourseID, new[] { s.StudentID }));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Enrollments;"));
    }

    [Fact]
    public void Enrollment_options_of_an_empty_school_is_empty() =>
        Assert.Empty(_enrollments.GetOptions(courseId: 1));

    [Fact]
    public void Enrollment_service_requires_its_repositories()
    {
        Assert.Throws<ArgumentNullException>(() => new EnrollmentService(null!, new StudentRepository(), TestAccess.FakeAdmin()));
        Assert.Throws<ArgumentNullException>(() => new EnrollmentService(new EnrollmentRepository(), null!, TestAccess.FakeAdmin()));
        Assert.Throws<ArgumentNullException>(() => new CourseService(null!, TestAccess.FakeAdmin()));
    }
}
