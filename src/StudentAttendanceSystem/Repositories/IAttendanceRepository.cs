using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Data access for attendance. Implementations contain SQL only, no business rules.</summary>
    public interface IAttendanceRepository
    {
        /// <summary>
        /// Inserts or updates the records in one transaction and reports, for each record,
        /// the status stored before and after the save.
        /// </summary>
        List<AttendanceChange> SaveAttendance(List<AttendanceRecord> records);

        /// <summary>Statuses already saved for a course on a given day, keyed by StudentID.</summary>
        Dictionary<int, string> GetStatusesByCourseAndDate(int courseId, DateTime date);

        /// <summary>History of a course, optionally limited to one day; newest first, then by name.</summary>
        List<AttendanceHistoryItem> GetHistory(int courseId, DateTime? date);

        /// <summary>Total absences per student in a course, keyed by StudentID.</summary>
        Dictionary<int, int> GetAbsenceCountsByCourse(int courseId);

        /// <summary>Total absences of one student in one course.</summary>
        int GetAbsenceCountByStudentAndCourse(int studentId, int courseId);
    }
}
