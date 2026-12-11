using System.Globalization;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>The dashboard figures are computed from the real records of a temporary database.</summary>
public class DashboardServiceTests : IDisposable
{
    private static readonly DateTime Monday = new(2026, 3, 2);

    private readonly TestDatabase _db = new();
    private readonly DashboardService _service = new(new DashboardRepository(), TestAccess.DatabaseAdmin());

    public void Dispose() => _db.Dispose();

    private static void Save(int courseId, DateTime day, params (int Student, string Status)[] rows) =>
        new AttendanceRepository().SaveAttendance(rows.Select(r => TestData.Record(r.Student, courseId, day, r.Status)).ToList());

    [Fact]
    public void Empty_database_gives_zeros_and_no_rate()
    {
        var summary = _service.GetSummary();

        Assert.Equal(new DatabaseTotals(0, 0, 0, 0, 0, 0, 0, 0, 0), summary.Totals);
        Assert.Null(summary.AttendanceRate);
        Assert.Empty(summary.Courses);
        Assert.Empty(summary.AtRisk);
        Assert.Empty(summary.RecentLessons);
    }

    [Fact]
    public void Totals_and_rates_match_the_records()
    {
        int a = TestData.AddStudent("1", "Ali"), b = TestData.AddStudent("2", "Banu"), c = TestData.AddStudent("3", "Cem");
        int math = TestData.AddCourse("M", "Math"), art = TestData.AddCourse("A", "Art");
        TestData.Enroll(math, a, b, c);
        TestData.Enroll(art, a);
        Save(math, Monday, (a, AttendanceStatus.Present), (b, AttendanceStatus.Absent), (c, AttendanceStatus.Excused));
        Save(math, Monday.AddDays(7), (a, AttendanceStatus.Present), (b, AttendanceStatus.Present), (c, AttendanceStatus.Present));

        var summary = _service.GetSummary();

        Assert.Equal(new DatabaseTotals(3, 2, 4, 2, 4, 1, 1, 0, 0), summary.Totals);
        Assert.Equal(6, summary.Records);
        Assert.Equal(4.0 / 6, summary.AttendanceRate!.Value, 6);

        var artRow = summary.Courses[0];                 // ordered by name: Art, Math
        Assert.Equal(("Art", 1, 0, 0), (artRow.CourseName, artRow.EnrolledStudents, artRow.Lessons, artRow.Records));
        Assert.Null(artRow.AttendanceRate);               // no lesson recorded yet

        var mathRow = summary.Courses[1];
        Assert.Equal(("Math", 3, 2, 6), (mathRow.CourseName, mathRow.EnrolledStudents, mathRow.Lessons, mathRow.Records));
        Assert.Equal(4.0 / 6, mathRow.AttendanceRate!.Value, 6);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(2, AbsenceRisk.OneLeft)]
    [InlineData(3, AbsenceRisk.LastWarning)]
    [InlineData(4, AbsenceRisk.Failed)]
    [InlineData(9, AbsenceRisk.Failed)]
    public void Risk_follows_the_absence_rule(int absences, AbsenceRisk? expected) =>
        Assert.Equal(expected, DashboardService.RiskFor(absences));

    [Fact]
    public void Students_close_to_the_limit_are_listed_per_course_most_absences_first()
    {
        int safe = TestData.AddStudent("1", "Safe"), warn = TestData.AddStudent("2", "Warned"), fail = TestData.AddStudent("3", "Failed");
        int course = TestData.AddCourse("C", "Course"), other = TestData.AddCourse("O", "Other");
        for (int week = 0; week < 4; week++)
        {
            var day = Monday.AddDays(7 * week);
            Save(course, day,
                (safe, week == 0 ? AttendanceStatus.Absent : AttendanceStatus.Present),   // 1 absence: not listed
                (warn, week < 3 ? AttendanceStatus.Absent : AttendanceStatus.Present),    // 3 absences: last warning
                (fail, AttendanceStatus.Absent));                                         // 4 absences: failed
        }
        Save(other, Monday, (warn, AttendanceStatus.Absent));
        Save(other, Monday.AddDays(1), (warn, AttendanceStatus.Absent));                // 2 in another course: one left

        var summary = _service.GetSummary();

        Assert.Equal(
            new[] { ("Failed", "Course", 4, AbsenceRisk.Failed), ("Warned", "Course", 3, AbsenceRisk.LastWarning), ("Warned", "Other", 2, AbsenceRisk.OneLeft) },
            summary.AtRisk.Select(r => (r.FullName, r.CourseName, r.Absences, r.Risk)));
        Assert.Equal(1, summary.StudentsAtRisk);          // "Warned", counted once over two courses
        Assert.Equal(1, summary.StudentsFailed);
        Assert.Equal(-1, summary.AtRisk[0].RemainingAbsences);
        Assert.Equal(2, summary.Courses.Single(c => c.CourseName == "Course").StudentsAtRisk);
    }

    [Fact]
    public void Recent_lessons_are_newest_first_with_their_counts()
    {
        int a = TestData.AddStudent("1"), b = TestData.AddStudent("2");
        int course = TestData.AddCourse("C", "Course");
        for (int i = 0; i < DashboardService.RecentLessonCount + 2; i++)
            Save(course, Monday.AddDays(i), (a, AttendanceStatus.Present), (b, i % 2 == 0 ? AttendanceStatus.Absent : AttendanceStatus.Excused));

        var lessons = _service.GetSummary().RecentLessons;

        Assert.Equal(DashboardService.RecentLessonCount, lessons.Count);
        Assert.Equal(Monday.AddDays(DashboardService.RecentLessonCount + 1), lessons[0].Date);
        Assert.Equal((1, 0, 1, 2), (lessons[0].Present, lessons[0].Absent, lessons[0].Excused, lessons[0].Total));
        Assert.True(lessons.Zip(lessons.Skip(1)).All(p => p.First.Date > p.Second.Date));
    }

    [Fact]
    public void Notification_counts_come_from_the_notification_log()
    {
        int a = TestData.AddStudent("1"), b = TestData.AddStudent("2"), c = TestData.AddStudent("3");
        int course = TestData.AddCourse("C");
        TestData.Enroll(course, a, b, c);
        var attendance = TestData.CreateAttendanceService(new FakeNotificationSender());
        var sheet = attendance.LoadSheet(new CourseRepository().GetAll().Single(), Monday);
        foreach (var e in sheet.Entries) e.Status = AttendanceStatus.Absent;
        attendance.Save(sheet);

        var totals = _service.GetSummary().Totals;

        Assert.Equal((3, 1), (totals.StudentNotifications, totals.InstructorAlerts));
    }

    [Fact]
    public void Service_requires_a_repository() =>
        Assert.Throws<ArgumentNullException>(() => new DashboardService(null!, TestAccess.FakeAdmin()));
}

public class PreferencesTests : IDisposable
{
    private readonly string _path = Path.Combine(TestDatabase.TempFolder, $"prefs-{Guid.NewGuid():N}.json");

    public PreferencesTests() => Directory.CreateDirectory(TestDatabase.TempFolder);

    public void Dispose()
    {
        foreach (var file in new[] { _path, _path + ".tmp" })
            if (File.Exists(file)) File.Delete(file);
    }

    [Fact]
    public void Theme_falls_back_until_one_is_saved_and_is_remembered_after_restart()
    {
        var first = new PreferencesService(new JsonPreferencesRepository(_path));
        Assert.Equal(ThemeMode.Dark, first.GetTheme(ThemeMode.Dark));

        Assert.True(first.TrySaveTheme(ThemeMode.Light));

        var afterRestart = new PreferencesService(new JsonPreferencesRepository(_path));
        Assert.Equal(ThemeMode.Light, afterRestart.GetTheme(ThemeMode.Dark));
        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{\"Theme\": \"Purple\"}")]
    [InlineData("{\"Theme\": \"7\"}")]
    [InlineData("")]
    public void Damaged_or_unknown_values_use_the_fallback(string content)
    {
        File.WriteAllText(_path, content);

        var prefs = new PreferencesService(new JsonPreferencesRepository(_path));

        Assert.Equal(ThemeMode.Light, prefs.GetTheme(ThemeMode.Light));
        Assert.True(prefs.TrySaveTheme(ThemeMode.Dark));             // a damaged file is replaced
        Assert.Equal(ThemeMode.Dark, prefs.GetTheme(ThemeMode.Light));
    }

    [Fact]
    public void Other_keys_are_kept_when_the_theme_is_saved()
    {
        var repo = new JsonPreferencesRepository(_path);
        repo.Set("Other", "value");

        new PreferencesService(repo).TrySaveTheme(ThemeMode.Dark);

        Assert.Equal("value", repo.Get("Other"));
    }

    [Fact]
    public void Arguments_are_checked()
    {
        Assert.Throws<ArgumentException>(() => new JsonPreferencesRepository(" "));
        Assert.Throws<ArgumentNullException>(() => new PreferencesService(null!));
    }
}

public class WeeklyAttendanceTests
{
    private static DayTotals Day(string date, int present, int absent, int excused = 0) => new(date, present, absent, excused);

    [Theory]
    [InlineData("2026-03-09", "2026-03-09")] // Monday
    [InlineData("2026-03-12", "2026-03-09")] // Thursday
    [InlineData("2026-03-15", "2026-03-09")] // Sunday belongs to the week that started on Monday
    public void Weeks_start_on_monday(string date, string monday) =>
        Assert.Equal(DateTime.Parse(monday, CultureInfo.InvariantCulture), DashboardService.WeekStart(DateTime.Parse(date, CultureInfo.InvariantCulture)));

    [Fact]
    public void Days_are_added_up_per_week_and_weeks_without_lessons_show_as_zero()
    {
        var weeks = DashboardService.Weeks(new[]
        {
            Day("2026-03-09", 8, 2), Day("2026-03-11", 9, 0, 1), // same week
            Day("2026-03-23", 5, 5)                              // a week later, after an empty week
        }, 8);

        Assert.Equal(new[] { "2026-03-09", "2026-03-16", "2026-03-23" }, weeks.Select(w => w.WeekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        Assert.Equal((17, 2, 1, 20), (weeks[0].Present, weeks[0].Absent, weeks[0].Excused, weeks[0].Total));
        Assert.Equal(17 / 20.0, weeks[0].Rate);
        Assert.Equal(0, weeks[1].Total);
        Assert.Null(weeks[1].Rate);
        Assert.Equal(0.5, weeks[2].Rate);
    }

    [Fact]
    public void Only_the_newest_weeks_are_kept()
    {
        var days = Enumerable.Range(0, 12).Select(i => Day(new DateTime(2026, 1, 5).AddDays(7 * i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), i, 0));
        var weeks = DashboardService.Weeks(days, 8);
        Assert.Equal(8, weeks.Count);
        Assert.Equal(new DateTime(2026, 3, 23), weeks[^1].WeekStart);
        Assert.Equal(4, weeks[0].Present);
    }

    [Fact]
    public void No_records_give_no_weeks_and_the_count_is_checked()
    {
        Assert.Empty(DashboardService.Weeks(Array.Empty<DayTotals>(), 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => DashboardService.Weeks(Array.Empty<DayTotals>(), 0));
    }

    [Fact]
    public void Summary_weeks_come_from_the_saved_attendance()
    {
        using var db = new TestDatabase(seedDemoData: true);
        var attendance = new AttendanceService(new EnrollmentRepository(), new AttendanceRepository(), new NotificationOutboxRepository(), new FakeNotificationSender(), TestAccess.DatabaseAdmin());
        var course = new CourseRepository().GetAll()[0];
        foreach (var date in new[] { new DateTime(2026, 3, 10), new DateTime(2026, 3, 24) })
        {
            var sheet = attendance.LoadSheet(course, date);
            sheet.Entries[0].Status = AttendanceStatus.Absent;
            attendance.Save(sheet);
        }

        var weeks = new DashboardService(new DashboardRepository(), TestAccess.DatabaseAdmin()).GetSummary().Weeks;

        Assert.Equal(3, weeks.Count);
        Assert.Equal((9, 1), (weeks[0].Present, weeks[0].Absent));
        Assert.Equal(0, weeks[1].Total);
        Assert.Equal((9, 1), (weeks[2].Present, weeks[2].Absent));
    }
}
