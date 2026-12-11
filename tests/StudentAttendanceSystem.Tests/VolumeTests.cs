using System.Diagnostics;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Reports;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;
using Xunit.Abstractions;

namespace StudentAttendanceSystem.Tests;

/// <summary>
/// Regression (audit D9): nothing showed how the application copes with a large school. A database
/// with 5,000 students, 10 courses of 500 students and 100 lessons each (500,000 attendance records)
/// is filled, and the screens and reports that read the most must stay usable. The limits are
/// generous, several times the time measured, so a slow CI computer does not fail them; they catch
/// a change that makes a query grow out of proportion (a missing index, a query per student).
/// </summary>
public class VolumeTests : IDisposable
{
    private const int Students = 5_000, Courses = 10, Lessons = 100;
    private static readonly DateTime FirstLesson = new(2026, 1, 5);

    private readonly TestDatabase _db = new();
    private readonly ITestOutputHelper _output;
    private readonly string _exports = Path.Combine(TestDatabase.TempFolder, "volume-" + Guid.NewGuid().ToString("N"));

    public VolumeTests(ITestOutputHelper output)
    {
        _output = output;
        // Fictional names; phone numbers in the 0555 000 xxxx range, like the demo data.
        _db.Execute($@"
WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {Students})
INSERT INTO Students (StudentNumber, FullName, Department, ClassLevel, PhoneNumber)
SELECT printf('3%07d', i), 'Volume Student ' || i, 'Software Engineering', '1', printf('0555000%04d', i) FROM n;
WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {Courses})
INSERT INTO Courses (CourseCode, CourseName, InstructorName) SELECT 'VOL' || i, 'Volume Course ' || i, 'Dr. Instructor A' FROM n;
INSERT INTO Enrollments (StudentID, CourseID)
SELECT S.StudentID, C.CourseID FROM Students S JOIN Courses C ON C.CourseCode = 'VOL' || ((S.StudentID - 1) % {Courses} + 1);
WITH RECURSIVE d(i) AS (SELECT 0 UNION ALL SELECT i + 1 FROM d WHERE i < {Lessons - 1})
INSERT INTO Attendance (StudentID, CourseID, AttendanceDate, Status)
SELECT E.StudentID, E.CourseID, date('{FirstLesson:yyyy-MM-dd}', '+' || d.i || ' days'),
       CASE (E.StudentID * 7 + d.i * 13) % 20 WHEN 0 THEN 'Absent' WHEN 1 THEN 'Excused' ELSE 'Present' END
FROM Enrollments E CROSS JOIN d;");
        Assert.Equal(Students * Lessons, _db.Scalar("SELECT COUNT(*) FROM Attendance;"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_exports)) Directory.Delete(_exports, recursive: true);
        _db.Dispose();
    }

    private readonly List<string> _slow = new();

    private T Timed<T>(string what, double limitSeconds, Func<T> action)
    {
        var watch = Stopwatch.StartNew();
        T result = action();
        watch.Stop();
        _output.WriteLine($"{what}: {watch.Elapsed.TotalSeconds:0.00} s (limit {limitSeconds} s)");
        if (watch.Elapsed.TotalSeconds > limitSeconds) _slow.Add($"{what}: {watch.Elapsed.TotalSeconds:0.0} s > {limitSeconds} s");
        return result;
    }

    [Fact]
    public void A_large_school_stays_usable()
    {
        var access = TestAccess.DatabaseAdmin();
        var period = new ReportRequest(ReportKind.StudentSummary, FirstLesson, FirstLesson.AddDays(Lessons - 1));

        var dashboard = Timed("Dashboard", 10, () => new DashboardService(new DashboardRepository(), access).GetSummary());
        Assert.Equal(Students, dashboard.Totals.Students);
        Assert.Equal(Students * Lessons, dashboard.Records);

        var students = Timed("Student list", 5, () => new StudentService(new StudentRepository(), access).GetAll());
        Assert.Equal(Students, students.Count);

        var course = new CourseService(new CourseRepository(), access).GetAll().Single(c => c.CourseCode == "VOL1");
        var attendance = new AttendanceService(new EnrollmentRepository(), new AttendanceRepository(),
            new NotificationOutboxRepository(), new FakeNotificationSender(), access);
        var sheet = Timed("Open a lesson of 500 students", 5, () => attendance.LoadSheet(course, FirstLesson.AddDays(Lessons)));
        Assert.Equal(Students / Courses, sheet.Entries.Count);
        foreach (var entry in sheet.Entries.Where((e, i) => i % 10 == 0)) entry.Status = AttendanceStatus.Absent;
        var saved = Timed("Save it, with its notifications", 10, () => attendance.Save(sheet));
        Assert.Equal(Students / Courses, saved.SavedRecords);

        var history = Timed("History of the course", 10, () => attendance.GetHistory(course.CourseID, null));
        Assert.Equal(Students / Courses * (Lessons + 1), history.Count);

        // One student at a time, as the attendance and history screens ask: must not read the whole course.
        var firstStudents = sheet.Entries.Take(100).Select(e => e.StudentID).ToList();
        var remaining = Timed("Absence limit of 100 students, one at a time", 2,
            () => firstStudents.Select(id => attendance.GetRemainingAbsenceRight(id, course.CourseID)).ToList());
        Assert.Equal(100, remaining.Count);

        var reports = new ReportService(new ReportRepository(), access,
            new IReportWriter[] { new ExcelReportWriter(), new PdfReportWriter(), new CsvReportWriter() }, new ManualClock());
        var summary = Timed("Student summary report", 15, () => reports.Build(period));
        Assert.Equal(Students, summary.Rows.Count);
        var courses = Timed("Course summary report", 15, () => reports.Build(period with { Kind = ReportKind.CourseSummary }));
        Assert.Equal(Courses, courses.Rows.Count);
        var records = Timed("Attendance records report of a course", 15,
            () => reports.Build(period with { Kind = ReportKind.AttendanceRecords, CourseId = course.CourseID }));
        Assert.Equal(Students / Courses * Lessons, records.Rows.Count);

        Directory.CreateDirectory(_exports);
        foreach (var (format, limit) in new[] { (ReportFormat.Excel, 30.0), (ReportFormat.Csv, 10.0), (ReportFormat.Pdf, 60.0) })
        {
            string file = Path.Combine(_exports, "summary." + format);
            var result = Timed($"Student summary as {format}", limit, () => reports.Export(period, format, file));
            Assert.True(result.Succeeded, string.Join(" ", result.Errors));
            Assert.True(new FileInfo(file).Length > 0);
        }


        var backup = Timed("Backup", 30, () => new BackupService(new BackupRepository(), access).CreateBackup());
        Assert.Equal(Students * Lessons + Students / Courses, backup.Rows("Attendance"));
        Assert.Empty(_slow);
    }
}
