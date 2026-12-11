using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>How close a student is to failing a course because of absences.</summary>
    public enum AbsenceRisk
    {
        /// <summary>One absence right left.</summary>
        OneLeft,
        /// <summary>No absence right left: the next absence fails the student.</summary>
        LastWarning,
        /// <summary>Failed the course because of absenteeism.</summary>
        Failed
    }

    public sealed record CourseOverview(
        int CourseID, string CourseCode, string CourseName, string InstructorName,
        int EnrolledStudents, int Lessons, int Records, double? AttendanceRate, int StudentsAtRisk);

    public sealed record StudentAtRisk(
        string StudentNumber, string FullName, string CourseName, int Absences, int RemainingAbsences, AbsenceRisk Risk)
    {
        public string RiskText => Risk switch
        {
            AbsenceRisk.Failed => L.T("Failed (absence limit exceeded)"),
            AbsenceRisk.LastWarning => L.T("Last warning: no absences left"),
            _ => L.T("1 absence left")
        };
    }

    public sealed record RecentLesson(string CourseName, DateTime Date, int Present, int Absent, int Excused)
    {
        public int Total => Present + Absent + Excused;
    }

    /// <summary>Attendance of one calendar week (Monday to Sunday) over all courses.</summary>
    public sealed record WeeklyAttendance(DateTime WeekStart, int Present, int Absent, int Excused)
    {
        public int Total => Present + Absent + Excused;
        public double? Rate => DashboardService.Rate(Present, Total);
    }

    /// <summary>Everything the dashboard shows, computed from the real records.</summary>
    public sealed record DashboardSummary(
        DatabaseTotals Totals,
        double? AttendanceRate,
        int StudentsAtRisk,
        int StudentsFailed,
        IReadOnlyList<CourseOverview> Courses,
        IReadOnlyList<StudentAtRisk> AtRisk,
        IReadOnlyList<RecentLesson> RecentLessons,
        IReadOnlyList<WeeklyAttendance> Weeks)
    {
        public int Records => Totals.Present + Totals.Absent + Totals.Excused;
    }

    /// <summary>Use case of the dashboard: summary statistics with the absence rule applied.</summary>
    public class DashboardService
    {
        public const int RecentLessonCount = 8;

        /// <summary>Number of weeks in the dashboard charts.</summary>
        public const int WeekCount = 8;

        private readonly IDashboardRepository _repository;
        private readonly Authorizer _access;

        public DashboardService(IDashboardRepository repository, Authorizer access)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _access = access ?? throw new ArgumentNullException(nameof(access));
        }

        /// <summary>Share of records marked Present; <c>null</c> when nothing was recorded yet.</summary>
        public static double? Rate(int present, int total) => total == 0 ? null : (double)present / total;

        /// <summary>
        /// Risk level for an absence count, or <c>null</c> while the student still has two or more
        /// absences left. Uses <see cref="AbsencePolicy"/>, so it follows the course rule.
        /// </summary>
        public static AbsenceRisk? RiskFor(int absences)
        {
            if (AbsencePolicy.IsFailed(absences)) return AbsenceRisk.Failed;
            return AbsencePolicy.RemainingAbsences(absences) switch
            {
                0 => AbsenceRisk.LastWarning,
                1 => AbsenceRisk.OneLeft,
                _ => null
            };
        }

        /// <summary>Monday of the week that contains <paramref name="date"/>.</summary>
        public static DateTime WeekStart(DateTime date) => date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

        /// <summary>
        /// Totals of the last <paramref name="count"/> weeks, ending with the newest week that has
        /// records. Weeks without lessons are included with zeros, so the chart shows the gaps.
        /// </summary>
        public static List<WeeklyAttendance> Weeks(IEnumerable<DayTotals> days, int count)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
            var byWeek = days
                .GroupBy(d => WeekStart(DateTime.ParseExact(d.AttendanceDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)))
                .ToDictionary(g => g.Key, g => (Present: g.Sum(d => d.Present), Absent: g.Sum(d => d.Absent), Excused: g.Sum(d => d.Excused)));
            if (byWeek.Count == 0) return new List<WeeklyAttendance>();

            // Ends with the newest week; starts no earlier than the first week with records.
            var last = byWeek.Keys.Max();
            count = Math.Min(count, (int)((last - byWeek.Keys.Min()).TotalDays / 7) + 1);
            return Enumerable.Range(0, count)
                .Select(i => last.AddDays(-7 * (count - 1 - i)))
                .Select(w => byWeek.TryGetValue(w, out var t)
                    ? new WeeklyAttendance(w, t.Present, t.Absent, t.Excused)
                    : new WeeklyAttendance(w, 0, 0, 0))
                .ToList();
        }

        public DashboardSummary GetSummary()
        {
            // Instructors only see the statistics of the courses assigned to them.
            var user = _access.Require(Permission.ViewDashboard);
            int? scope = _access.CourseScope(user);
            var totals = _repository.GetTotals(scope);

            // Students who have at most one absence right left in a course.
            var rows = _repository.GetStudentsWithAbsences(AbsencePolicy.MaxAllowedAbsences - 1, scope)
                .Select(a => (Row: a, Risk: RiskFor(a.Absences)))
                .Where(x => x.Risk != null)
                .ToList();

            var atRisk = rows
                .Select(x => new StudentAtRisk(x.Row.StudentNumber, x.Row.FullName, x.Row.CourseName,
                    x.Row.Absences, AbsencePolicy.RemainingAbsences(x.Row.Absences), x.Risk!.Value))
                .ToList();

            var riskByCourse = rows.GroupBy(x => x.Row.CourseID).ToDictionary(g => g.Key, g => g.Count());
            var riskStudents = rows.Where(x => x.Risk != AbsenceRisk.Failed).Select(x => x.Row.StudentID).Distinct().Count();
            var failedStudents = rows.Where(x => x.Risk == AbsenceRisk.Failed).Select(x => x.Row.StudentID).Distinct().Count();

            var courses = _repository.GetCourseTotals(scope).Select(c =>
            {
                int records = c.Present + c.Absent + c.Excused;
                return new CourseOverview(c.CourseID, c.CourseCode, c.CourseName, c.InstructorName,
                    c.EnrolledStudents, c.Lessons, records, Rate(c.Present, records),
                    riskByCourse.TryGetValue(c.CourseID, out int n) ? n : 0);
            }).ToList();

            var recent = _repository.GetRecentLessons(RecentLessonCount, scope)
                .Select(l => new RecentLesson(l.CourseName, DateTime.ParseExact(l.AttendanceDate, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture), l.Present, l.Absent, l.Excused))
                .ToList();

            int records = totals.Present + totals.Absent + totals.Excused;
            return new DashboardSummary(
                totals,
                Rate(totals.Present, records),
                riskStudents,
                failedStudents,
                courses,
                atRisk,
                recent,
                Weeks(_repository.GetDailyTotals(scope), WeekCount));
        }
    }
}
