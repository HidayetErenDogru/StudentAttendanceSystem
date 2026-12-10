using System.Globalization;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Repositories;
using Xunit;

namespace StudentAttendanceSystem.Tests;

public class DbDateTests : IDisposable
{
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;

    public void Dispose() => CultureInfo.CurrentCulture = _originalCulture;

    [Theory]
    [InlineData("th-TH")] // Thai Buddhist calendar: year 2569 instead of 2026
    [InlineData("ar-SA")] // Hijri (Um Al Qura) calendar
    [InlineData("tr-TR")]
    [InlineData("en-US")]
    public void ToDb_always_uses_gregorian_iso_format(string culture)
    {
        CultureInfo.CurrentCulture = new CultureInfo(culture);

        Assert.Equal("2026-12-10", DbDate.ToDb(new DateTime(2026, 12, 10, 15, 30, 0)));
    }

    [Fact]
    public void SaveAttendance_stores_gregorian_date_under_thai_culture()
    {
        using var db = new TestDatabase();
        int student = TestData.AddStudent("1001");
        int course = TestData.AddCourse("SE101");
        CultureInfo.CurrentCulture = new CultureInfo("th-TH");

        new AttendanceRepository().SaveAttendance(new()
        {
            TestData.Record(student, course, new DateTime(2026, 12, 10), "Present")
        });

        Assert.Equal(1, db.Scalar("SELECT COUNT(*) FROM Attendance WHERE AttendanceDate='2026-12-10';"));
    }
}
