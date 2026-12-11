using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>Student rules tested against an in-memory repository (no database needed).</summary>
public class StudentServiceTests
{
    private readonly FakeStudentRepository _repo = new();
    private readonly StudentService _service;

    public StudentServiceTests() => _service = new StudentService(_repo, TestAccess.FakeAdmin());

    [Fact]
    public void Constructor_requires_a_repository() =>
        Assert.Throws<ArgumentNullException>(() => new StudentService(null!, TestAccess.FakeAdmin()));

    [Theory]
    [InlineData("", "Name", "Student Number is required.")]
    [InlineData("  ", "Name", "Student Number is required.")]
    [InlineData("100", "", "Full Name is required.")]
    public void Add_rejects_missing_required_fields_without_touching_the_repository(string number, string name, string error)
    {
        var result = _service.Add(new Student { StudentNumber = number, FullName = name });

        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Contains(error, result.Errors);
        Assert.Equal(0, _repo.Calls);
    }

    [Fact]
    public void Add_trims_required_fields_and_stores_empty_optional_fields_as_null()
    {
        var result = _service.Add(new Student
        {
            StudentNumber = "  100 ", FullName = " Ali Yılmaz ", Department = "  ", ClassLevel = "", PhoneNumber = " 0555 "
        });

        Assert.True(result.Succeeded);
        var saved = Assert.Single(_repo.Stored);
        Assert.Equal("100", saved.StudentNumber);
        Assert.Equal("Ali Yılmaz", saved.FullName);
        Assert.Null(saved.Department);
        Assert.Null(saved.ClassLevel);
        Assert.Equal("0555", saved.PhoneNumber);
    }

    [Fact]
    public void Add_reports_a_duplicate_student_number()
    {
        _service.Add(new Student { StudentNumber = "100", FullName = "A" });

        var result = _service.Add(new Student { StudentNumber = "100", FullName = "B" });

        Assert.Equal(ResultStatus.Duplicate, result.Status);
        Assert.Equal("Student number 100 is already registered.", result.Message);
        Assert.Single(_repo.Stored);
    }

    [Fact]
    public void Update_reports_a_number_that_belongs_to_another_student()
    {
        _service.Add(new Student { StudentNumber = "100", FullName = "A" });
        _service.Add(new Student { StudentNumber = "200", FullName = "B" });

        var result = _service.Update(new Student { StudentID = 2, StudentNumber = "100", FullName = "B" });

        Assert.Equal(ResultStatus.Duplicate, result.Status);
        Assert.Equal("Student number 100 belongs to another student.", result.Message);
    }

    [Fact]
    public void Update_validates_like_add()
    {
        var result = _service.Update(new Student { StudentID = 1, StudentNumber = "100", FullName = " " });

        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Equal(0, _repo.Calls);
    }

    [Fact]
    public void Update_and_delete_report_a_student_that_no_longer_exists()
    {
        Assert.Equal(ResultStatus.NotFound, _service.Update(new Student { StudentID = 42, StudentNumber = "1", FullName = "X" }).Status);
        Assert.Equal(ResultStatus.NotFound, _service.Delete(42).Status);
    }

    [Fact]
    public void Delete_removes_the_student()
    {
        _service.Add(new Student { StudentNumber = "100", FullName = "A" });

        Assert.True(_service.Delete(1).Succeeded);
        Assert.Empty(_repo.Stored);
    }

    [Fact]
    public void CountAttendanceRecords_comes_from_the_repository()
    {
        _repo.AttendanceCount = 7;
        Assert.Equal(7, _service.CountAttendanceRecords(1));
    }
}

/// <summary>Course rules tested against an in-memory repository.</summary>
public class CourseServiceTests
{
    private readonly FakeCourseRepository _repo = new();
    private readonly CourseService _service;

    public CourseServiceTests() => _service = new CourseService(_repo, TestAccess.FakeAdmin(_repo));

    [Fact]
    public void Add_requires_a_course_name()
    {
        var result = _service.Add(new Course { CourseCode = "SE1", CourseName = "  " });

        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Contains("Course Name is required.", result.Errors);
        Assert.Equal(0, _repo.Calls);
    }

    [Fact]
    public void Add_trims_the_name_and_stores_empty_optional_fields_as_null()
    {
        Assert.True(_service.Add(new Course { CourseCode = " ", CourseName = " Networks ", InstructorName = "" }).Succeeded);

        var saved = Assert.Single(_repo.Stored);
        Assert.Equal("Networks", saved.CourseName);
        Assert.Null(saved.CourseCode);
        Assert.Null(saved.InstructorName);
    }

    [Fact]
    public void Update_and_delete_report_a_course_that_no_longer_exists()
    {
        Assert.Equal(ResultStatus.NotFound, _service.Update(new Course { CourseID = 9, CourseName = "X" }).Status);
        Assert.Equal(ResultStatus.NotFound, _service.Delete(9).Status);
    }

    [Fact]
    public void Update_changes_an_existing_course()
    {
        _service.Add(new Course { CourseName = "Old" });

        Assert.True(_service.Update(new Course { CourseID = 1, CourseName = "New" }).Succeeded);
        Assert.Equal("New", _repo.Stored.Single().CourseName);
    }
}
