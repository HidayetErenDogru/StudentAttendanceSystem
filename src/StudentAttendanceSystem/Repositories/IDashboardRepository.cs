using System.Collections.Generic;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Read-only aggregate queries for the dashboard. Counts only; rules live in the services.</summary>
    public interface IDashboardRepository
    {
        DatabaseTotals GetTotals();

        /// <summary>One row per course, ordered by course name.</summary>
        List<CourseTotals> GetCourseTotals();

        /// <summary>Students with at least <paramref name="minimumAbsences"/> absences in a course, most absences first.</summary>
        List<StudentCourseAbsences> GetStudentsWithAbsences(int minimumAbsences);

        /// <summary>The most recently recorded lessons, newest first.</summary>
        List<LessonTotals> GetRecentLessons(int count);

        /// <summary>Attendance counts per day over all courses, oldest first.</summary>
        List<DayTotals> GetDailyTotals();
    }
}
