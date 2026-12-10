using System.Collections.Generic;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Data access for which students take which course.</summary>
    public interface IEnrollmentRepository
    {
        /// <summary>Students enrolled in the course, ordered by full name.</summary>
        List<Student> GetStudentsByCourse(int courseId);

        /// <summary>IDs of the students enrolled in the course.</summary>
        HashSet<int> GetEnrolledStudentIds(int courseId);

        /// <summary>
        /// Makes exactly <paramref name="studentIds"/> the course's students, in one transaction.
        /// Attendance already recorded is never deleted by this.
        /// </summary>
        void SetEnrollments(int courseId, IEnumerable<int> studentIds);
    }
}
