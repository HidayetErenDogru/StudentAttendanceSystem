using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class StudentRepositoryTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly StudentRepository _repo = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Add_then_GetAll_returns_the_student()
    {
        _repo.Add(new Student
        {
            StudentNumber = "1001",
            FullName = "Test Student",
            Department = "SE",
            ClassLevel = "4",
            PhoneNumber = "05550000099"
        });

        var s = Assert.Single(_repo.GetAll());
        Assert.Equal("1001", s.StudentNumber);
        Assert.Equal("Test Student", s.FullName);
        Assert.Equal("SE", s.Department);
        Assert.Equal("4", s.ClassLevel);
        Assert.Equal("05550000099", s.PhoneNumber);
    }

    [Fact]
    public void GetAll_is_ordered_by_full_name()
    {
        TestData.AddStudent("1", "Zeta");
        TestData.AddStudent("2", "Alpha");

        Assert.Equal(new[] { "Alpha", "Zeta" }, _repo.GetAll().Select(s => s.FullName));
    }

    [Fact]
    public void Phone_number_is_optional()
    {
        TestData.AddStudent("1001", phone: null);

        Assert.Null(Assert.Single(_repo.GetAll()).PhoneNumber);
    }

    [Fact]
    public void Update_changes_the_stored_fields()
    {
        int id = TestData.AddStudent("1001", "Old Name");

        _repo.Update(new Student { StudentID = id, StudentNumber = "1002", FullName = "New Name" });

        var s = Assert.Single(_repo.GetAll());
        Assert.Equal("1002", s.StudentNumber);
        Assert.Equal("New Name", s.FullName);
    }

    [Fact]
    public void Delete_removes_the_student()
    {
        int id = TestData.AddStudent("1001");
        TestData.AddStudent("1002");

        _repo.Delete(id);

        Assert.Equal("1002", Assert.Single(_repo.GetAll()).StudentNumber);
    }
}
