using System;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Remembers sent notifications so each one is sent at most once per lesson.</summary>
    public interface INotificationLogRepository
    {
        /// <summary>Records the absence SMS for a student's lesson.</summary>
        /// <returns><c>true</c> if this is the first time; <c>false</c> if it was already sent.</returns>
        bool TryRecordStudentAbsence(int courseId, DateTime date, int studentId);

        /// <summary>Records the instructor alert for a lesson.</summary>
        /// <returns><c>true</c> if this is the first time; <c>false</c> if it was already sent.</returns>
        bool TryRecordInstructorAlert(int courseId, DateTime date);
    }
}
