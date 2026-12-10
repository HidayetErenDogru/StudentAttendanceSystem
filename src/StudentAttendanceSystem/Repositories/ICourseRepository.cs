using System.Collections.Generic;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Data access for courses. Implementations contain SQL only, no business rules.</summary>
    public interface ICourseRepository
    {
        /// <summary>All courses, ordered by course name.</summary>
        List<Course> GetAll();

        void Add(Course course);

        /// <returns>Number of rows updated (0 if the course no longer exists).</returns>
        int Update(Course course);

        /// <summary>Deletes the course and its attendance in one transaction.</summary>
        /// <returns>Number of course rows deleted (0 if the course no longer exists).</returns>
        int Delete(int courseId);

        /// <summary>Number of attendance records that belong to the course.</summary>
        int CountAttendanceRecords(int courseId);
    }
}
