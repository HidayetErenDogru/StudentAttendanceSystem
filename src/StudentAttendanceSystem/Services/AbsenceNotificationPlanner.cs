using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Decides who gets notified after attendance is saved. Notifications are based on what
    /// actually changed in the database, so saving the same attendance again sends nothing.
    /// </summary>
    public static class AbsenceNotificationPlanner
    {
        /// <summary>Minimum number of absent students in one lesson that triggers an instructor alert.</summary>
        public const int InstructorAlertThreshold = 3;

        /// <summary>Students whose record became an absence with this save (one SMS each).</summary>
        public static List<int> StudentsToNotify(IEnumerable<AttendanceChange> changes) =>
            changes.Where(c => c.IsNewAbsence).Select(c => c.StudentID).Distinct().ToList();

        /// <summary>Number of students recorded absent after the save.</summary>
        public static int AbsentCount(IEnumerable<AttendanceChange> changes) =>
            changes.Count(c => c.NewStatus == AttendanceStatus.Absent);

        /// <summary>
        /// The instructor is alerted only when the lesson has at least the threshold of absences
        /// AND this save added a new absence. Re-saving unchanged attendance does not repeat the alert.
        /// </summary>
        public static bool ShouldAlertInstructor(IReadOnlyCollection<AttendanceChange> changes) =>
            changes.Any(c => c.IsNewAbsence) && AbsentCount(changes) >= InstructorAlertThreshold;
    }
}
