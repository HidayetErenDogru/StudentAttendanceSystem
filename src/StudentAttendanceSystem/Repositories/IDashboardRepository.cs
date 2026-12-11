using System.Collections.Generic;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Read-only aggregate queries for the dashboard. Counts only; rules live in the services.</summary>
    /// <remarks>
    /// <c>instructorUserId</c> limits every count to the courses assigned to that instructor;
    /// null counts every course.
    /// </remarks>
    public interface IDashboardRepository
    {
        DatabaseTotals GetTotals(int? instructorUserId);

        /// <summary>One row per course, ordered by course name.</summary>
        List<CourseTotals> GetCourseTotals(int? instructorUserId);

        /// <summary>Students with at least <paramref name="minimumAbsences"/> absences in a course, most absences first.</summary>
        List<StudentCourseAbsences> GetStudentsWithAbsences(int minimumAbsences, int? instructorUserId);

        /// <summary>The most recently recorded lessons, newest first.</summary>
        List<LessonTotals> GetRecentLessons(int count, int? instructorUserId);

        /// <summary>Attendance counts per day over all courses, oldest first.</summary>
        List<DayTotals> GetDailyTotals(int? instructorUserId);
    }
}
