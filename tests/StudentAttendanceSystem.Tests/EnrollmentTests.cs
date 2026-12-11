using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>H6: course enrollments decide who appears on a course's attendance sheet.</summary>
public class EnrollmentTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 5, 4);

    private readonly TestDatabase _db = new();
    private readonly EnrollmentRepository _repo = new();
    private readonly EnrollmentService _service;
    private readonly int _course;
    private readonly int _otherCourse;
    private readonly int _ali, _zeynep, _bora;

    public EnrollmentTests()
    {
        _service = new EnrollmentService(_repo, new StudentRepository(), TestAccess.DatabaseAdmin());
        _course = TestData.AddCourse("C1", "Course One");
        _otherCourse = TestData.AddCourse("C2", "Course Two");
        _zeynep = TestData.AddStudent("3", "Zeynep");
        _ali = TestData.AddStudent("1", "Ali");
        _bora = TestData.AddStudent("2", "Bora");
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void New_course_has_no_students()
    {
        Assert.Empty(_repo.GetStudentsByCourse(_course));
    }

    [Fact]
    public void Only_enrolled_students_are_listed_ordered_by_name()
    {
        _repo.SetEnrollments(_course, new[] { _zeynep, _ali });
        _repo.SetEnrollments(_otherCourse, new[] { _bora });

        Assert.Equal(new[] { "Ali", "Zeynep" }, _repo.GetStudentsByCourse(_course).Select(s => s.FullName));
        Assert.Equal(new[] { _bora }, _repo.GetEnrolledStudentIds(_otherCourse));
    }

    [Fact]
    public void SetEnrollments_replaces_the_list_and_ignores_duplicates()
    {
        _repo.SetEnrollments(_course, new[] { _ali, _bora });
        _repo.SetEnrollments(_course, new[] { _zeynep, _zeynep, _bora });

        Assert.Equal(new HashSet<int> { _zeynep, _bora }, _repo.GetEnrolledStudentIds(_course));
    }

    [Fact]
    public void Enrolling_an_unknown_student_fails_and_keeps_the_old_list()
    {
        _repo.SetEnrollments(_course, new[] { _ali });

        Assert.ThrowsAny<Exception>(() => _repo.SetEnrollments(_course, new[] { _bora, 999 }));

        Assert.Equal(new HashSet<int> { _ali }, _repo.GetEnrolledStudentIds(_course));   // rolled back
    }

    [Fact]
    public void Unenrolling_keeps_recorded_attendance_in_the_history()
    {
        _repo.SetEnrollments(_course, new[] { _ali });
        new AttendanceRepository().SaveAttendance(new() { TestData.Record(_ali, _course, Day, AttendanceStatus.Absent) });

        _repo.SetEnrollments(_course, Array.Empty<int>());

        Assert.Single(new AttendanceRepository().GetHistory(_course, null));
    }

    [Fact]
    public void Deleting_an_enrolled_student_or_course_removes_their_enrollments()
    {
        _repo.SetEnrollments(_course, new[] { _ali, _bora });
        _repo.SetEnrollments(_otherCourse, new[] { _ali });

        Assert.Equal(1, new StudentRepository().Delete(_ali));
        Assert.Equal(new HashSet<int> { _bora }, _repo.GetEnrolledStudentIds(_course));

        Assert.Equal(1, new CourseRepository().Delete(_course));
        Assert.Equal(0, _db.Scalar($"SELECT COUNT(*) FROM Enrollments WHERE CourseID = {_course};"));
    }

    [Fact]
    public void Service_lists_every_student_with_their_enrollment_state()
    {
        _service.Save(_course, new[] { _bora });

        var options = _service.GetOptions(_course);

        Assert.Equal(new[] { "Ali", "Bora", "Zeynep" }, options.Select(o => o.Student.FullName));
        Assert.Equal(new[] { false, true, false }, options.Select(o => o.Enrolled));
        Assert.Equal("2 - Bora", options[1].ToString());
    }

    [Fact]
    public void Attendance_sheet_shows_only_enrolled_students()
    {
        _service.Save(_course, new[] { _ali, _zeynep });
        var attendance = TestData.CreateAttendanceService(new FakeNotificationSender());

        var sheet = attendance.LoadSheet(new Course { CourseID = _course, CourseName = "Course One" }, Day);

        Assert.Equal(new[] { "Ali", "Zeynep" }, sheet.Entries.Select(e => e.FullName));
    }

    [Fact]
    public void Demo_data_enrolls_every_student_in_every_course()
    {
        using var demo = new TestDatabase(seedDemoData: true);

        Assert.Equal(40, demo.Scalar("SELECT COUNT(*) FROM Enrollments;"));
    }
}
