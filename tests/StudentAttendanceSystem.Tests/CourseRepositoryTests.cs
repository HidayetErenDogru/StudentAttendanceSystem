using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class CourseRepositoryTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly CourseRepository _repo = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Add_then_GetAll_returns_the_course()
    {
        _repo.Add(new Course { CourseCode = "SE101", CourseName = "Intro", InstructorName = "Dr. Instructor X" });

        var c = Assert.Single(_repo.GetAll());
        Assert.Equal("SE101", c.CourseCode);
        Assert.Equal("Intro", c.CourseName);
        Assert.Equal("Dr. Instructor X", c.InstructorName);
    }

    [Fact]
    public void GetAll_is_ordered_by_course_name()
    {
        TestData.AddCourse("B", "Zeta");
        TestData.AddCourse("A", "Alpha");

        Assert.Equal(new[] { "Alpha", "Zeta" }, _repo.GetAll().Select(c => c.CourseName));
    }

    [Fact]
    public void Update_changes_the_stored_fields()
    {
        int id = TestData.AddCourse("SE101", "Old");

        _repo.Update(new Course { CourseID = id, CourseCode = "SE102", CourseName = "New" });

        var c = Assert.Single(_repo.GetAll());
        Assert.Equal("SE102", c.CourseCode);
        Assert.Equal("New", c.CourseName);
    }

    [Fact]
    public void Delete_removes_the_course()
    {
        int id = TestData.AddCourse("SE101");
        TestData.AddCourse("SE102");

        _repo.Delete(id);

        Assert.Equal("SE102", Assert.Single(_repo.GetAll()).CourseCode);
    }
}
