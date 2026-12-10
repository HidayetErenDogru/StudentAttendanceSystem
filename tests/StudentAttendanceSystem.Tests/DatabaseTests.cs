using StudentAttendanceSystem.Data;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class DatabaseTests : IDisposable
{
    private readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Tests_use_a_temporary_database_outside_the_application_folder()
    {
        string path = Database.GetDatabasePath();

        Assert.Equal(_db.Path, path);
        Assert.StartsWith(TestDatabase.TempFolder, path);
        Assert.False(path.StartsWith(AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void InitializeDatabase_creates_all_tables()
    {
        long tables = _db.Scalar(
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('Students','Courses','Attendance');");

        Assert.Equal(3, tables);
    }

    [Fact]
    public void InitializeDatabase_without_seed_leaves_tables_empty()
    {
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Students;"));
        Assert.Equal(0, _db.Scalar("SELECT COUNT(*) FROM Courses;"));
    }

    [Fact]
    public void Seeding_adds_demo_data_once()
    {
        Database.InitializeDatabase(seedDemoData: true);
        Database.InitializeDatabase(seedDemoData: true);

        Assert.Equal(10, _db.Scalar("SELECT COUNT(*) FROM Students;"));
        Assert.Equal(4, _db.Scalar("SELECT COUNT(*) FROM Courses;"));
    }

    [Fact]
    public void Demo_phone_numbers_are_fictional()
    {
        Database.InitializeDatabase(seedDemoData: true);

        long realLooking = _db.Scalar(
            "SELECT COUNT(*) FROM Students WHERE PhoneNumber NOT LIKE '0555000%';");

        Assert.Equal(0, realLooking);
    }
}
