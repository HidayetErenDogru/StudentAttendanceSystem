using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class InputValidatorTests
{
    [Fact]
    public void Valid_student_has_no_errors_even_without_phone()
    {
        var s = new Student { StudentNumber = "1001", FullName = "Test Student", PhoneNumber = null };

        Assert.Empty(InputValidator.ValidateStudent(s));
    }

    [Theory]
    [InlineData("", "Test Student", "Student Number is required.")]
    [InlineData("   ", "Test Student", "Student Number is required.")]
    [InlineData("1001", "", "Full Name is required.")]
    [InlineData("1001", "  ", "Full Name is required.")]
    public void Student_number_and_name_are_required(string number, string name, string expectedError)
    {
        var errors = InputValidator.ValidateStudent(new Student { StudentNumber = number, FullName = name });

        Assert.Equal(new[] { expectedError }, errors);
    }

    [Fact]
    public void Empty_student_reports_both_errors()
    {
        Assert.Equal(2, InputValidator.ValidateStudent(new Student()).Count);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Operating Systems", true)]
    public void Course_name_is_required(string name, bool valid)
    {
        Assert.Equal(valid, InputValidator.ValidateCourse(new Course { CourseName = name }).Count == 0);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  0555 000 00 01 ", "0555 000 00 01")]
    public void TextOrNull_trims_and_turns_empty_into_null(string? input, string? expected)
    {
        Assert.Equal(expected, InputValidator.TextOrNull(input));
    }
}

public class StudentAndCourseSaveTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly StudentRepository _students = new();
    private readonly CourseRepository _courses = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Adding_a_duplicate_student_number_throws_a_clear_exception()
    {
        TestData.AddStudent("1001", "First");

        var ex = Assert.Throws<DuplicateStudentNumberException>(() =>
            _students.Add(new Student { StudentNumber = "1001", FullName = "Second" }));

        Assert.Equal("1001", ex.StudentNumber);
        Assert.Single(_students.GetAll());
    }

    [Fact]
    public void Updating_to_another_students_number_throws_a_clear_exception()
    {
        TestData.AddStudent("1001", "First");
        int second = TestData.AddStudent("1002", "Second");

        Assert.Throws<DuplicateStudentNumberException>(() =>
            _students.Update(new Student { StudentID = second, StudentNumber = "1001", FullName = "Second" }));
    }

    [Fact]
    public void Updating_a_student_and_keeping_the_same_number_is_allowed()
    {
        int id = TestData.AddStudent("1001", "Old");

        int updated = _students.Update(new Student { StudentID = id, StudentNumber = "1001", FullName = "New" });

        Assert.Equal(1, updated);
        Assert.Equal("New", Assert.Single(_students.GetAll()).FullName);
    }

    [Fact]
    public void Two_students_without_phone_can_be_added()
    {
        // Optional fields are stored as NULL, which never collides with another row.
        _students.Add(new Student { StudentNumber = "1001", FullName = "A", PhoneNumber = InputValidator.TextOrNull("") });
        _students.Add(new Student { StudentNumber = "1002", FullName = "B", PhoneNumber = InputValidator.TextOrNull("  ") });

        Assert.Equal(2, _db.Scalar("SELECT COUNT(*) FROM Students WHERE PhoneNumber IS NULL;"));
    }

    [Fact]
    public void Updating_a_deleted_student_reports_zero_rows()
    {
        int id = TestData.AddStudent("1001");
        _students.Delete(id);

        Assert.Equal(0, _students.Update(new Student { StudentID = id, StudentNumber = "1001", FullName = "X" }));
        Assert.Empty(_students.GetAll());
    }

    [Fact]
    public void Updating_a_deleted_course_reports_zero_rows()
    {
        int id = TestData.AddCourse("SE101");
        _courses.Delete(id);

        Assert.Equal(0, _courses.Update(new Course { CourseID = id, CourseName = "X" }));
        Assert.Empty(_courses.GetAll());
    }
}
