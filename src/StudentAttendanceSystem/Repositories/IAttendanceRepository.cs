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

        /// <summary>
        /// Inserts or updates the records and, in the same transaction, queues the notifications
        /// that <paramref name="plan"/> decides from the changes (notification log and outbox).
        /// Either all of it is stored or, if any part fails, none of it.
        /// </summary>
        AttendanceSaveOutcome SaveAttendance(List<AttendanceRecord> records,
            Func<AttendanceSaveChanges, IReadOnlyList<NewOutboxMessage>> plan, DateTime nowUtc);

        /// <summary>Statuses already saved for a course on a given day, keyed by StudentID.</summary>
        Dictionary<int, string> GetStatusesByCourseAndDate(int courseId, DateTime date);

        /// <summary>History of a course, optionally limited to one day; newest first, then by name.</summary>
        List<AttendanceHistoryItem> GetHistory(int courseId, DateTime? date);

        /// <summary>Total absences per student in a course, keyed by StudentID.</summary>
        Dictionary<int, int> GetAbsenceCountsByCourse(int courseId);

        /// <summary>Total absences of one student in one course.</summary>
        int GetAbsenceCountByStudentAndCourse(int studentId, int courseId);
    }

    /// <summary>What a save changed, given to the notification plan while the transaction is still open.</summary>
    public sealed class AttendanceSaveChanges
    {
        private readonly Func<int, IReadOnlyDictionary<int, int>> _absenceCounts;

        public AttendanceSaveChanges(IReadOnlyList<AttendanceChange> changes, Func<int, IReadOnlyDictionary<int, int>> absenceCounts)
        {
            Changes = changes ?? throw new ArgumentNullException(nameof(changes));
            _absenceCounts = absenceCounts ?? throw new ArgumentNullException(nameof(absenceCounts));
        }

        /// <summary>The status of each record before and after the save.</summary>
        public IReadOnlyList<AttendanceChange> Changes { get; }

        /// <summary>Total absences per student in the course, counted after the save in the same transaction.</summary>
        public IReadOnlyDictionary<int, int> AbsenceCountsByCourse(int courseId) => _absenceCounts(courseId);
    }

    /// <summary>
    /// The result of a save with notifications: the changes and, in the order the plan returned the
    /// messages, the outbox ID of each one (null when the lesson already had that notification).
    /// </summary>
    public sealed record AttendanceSaveOutcome(List<AttendanceChange> Changes, IReadOnlyList<long?> OutboxIds);
}
