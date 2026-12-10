using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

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
            AbsenceRisk.Failed => "Failed (absence limit exceeded)",
            AbsenceRisk.LastWarning => "Last warning: no absences left",
            _ => "1 absence left"
        };
    }

    public sealed record RecentLesson(string CourseName, DateTime Date, int Present, int Absent, int Excused)
    {
        public int Total => Present + Absent + Excused;
    }

    /// <summary>Everything the dashboard shows, computed from the real records.</summary>
    public sealed record DashboardSummary(
        DatabaseTotals Totals,
        double? AttendanceRate,
        int StudentsAtRisk,
        int StudentsFailed,
        IReadOnlyList<CourseOverview> Courses,
        IReadOnlyList<StudentAtRisk> AtRisk,
        IReadOnlyList<RecentLesson> RecentLessons)
    {
        public int Records => Totals.Present + Totals.Absent + Totals.Excused;
    }

    /// <summary>Use case of the dashboard: summary statistics with the absence rule applied.</summary>
    public class DashboardService
    {
        public const int RecentLessonCount = 8;

        private readonly IDashboardRepository _repository;

        public DashboardService(IDashboardRepository repository)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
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

        public DashboardSummary GetSummary()
        {
            var totals = _repository.GetTotals();

            // Students who have at most one absence right left in a course.
            var rows = _repository.GetStudentsWithAbsences(AbsencePolicy.MaxAllowedAbsences - 1)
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

            var courses = _repository.GetCourseTotals().Select(c =>
            {
                int records = c.Present + c.Absent + c.Excused;
                return new CourseOverview(c.CourseID, c.CourseCode, c.CourseName, c.InstructorName,
                    c.EnrolledStudents, c.Lessons, records, Rate(c.Present, records),
                    riskByCourse.TryGetValue(c.CourseID, out int n) ? n : 0);
            }).ToList();

            var recent = _repository.GetRecentLessons(RecentLessonCount)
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
                recent);
        }
    }
}
