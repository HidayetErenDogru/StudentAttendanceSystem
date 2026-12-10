using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Use cases of the attendance and history screens: loading a lesson, saving it,
    /// deciding who is notified and applying the absence rule.
    /// </summary>
    public class AttendanceService
    {
        private readonly IEnrollmentRepository _enrollments;
        private readonly IAttendanceRepository _attendance;
        private readonly INotificationLogRepository _notificationLog;
        private readonly INotificationSender _notifications;

        public AttendanceService(
            IEnrollmentRepository enrollments,
            IAttendanceRepository attendance,
            INotificationLogRepository notificationLog,
            INotificationSender notifications)
        {
            _enrollments = enrollments ?? throw new ArgumentNullException(nameof(enrollments));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));
            _notificationLog = notificationLog ?? throw new ArgumentNullException(nameof(notificationLog));
            _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        }

        /// <summary>
        /// The students enrolled in the course for a lesson. Statuses already saved for that course
        /// and day are pre-filled, so saving again updates them instead of resetting everybody to "Present".
        /// </summary>
        public AttendanceSheet LoadSheet(Course course, DateTime date)
        {
            ArgumentNullException.ThrowIfNull(course);

            var existing = _attendance.GetStatusesByCourseAndDate(course.CourseID, date.Date);

            var entries = _enrollments.GetStudentsByCourse(course.CourseID).Select(s => new AttendanceEntry
            {
                StudentID = s.StudentID,
                StudentNumber = s.StudentNumber,
                FullName = s.FullName,
                Status = existing.TryGetValue(s.StudentID, out var saved) ? saved : AttendanceStatus.Present
            }).ToList();

            return new AttendanceSheet(course, date, entries, existing.Count);
        }

        /// <summary>
        /// Saves the sheet in one transaction, then notifies based on what actually changed.
        /// Each notification is sent at most once per lesson: saving again, or marking a student
        /// Absent -> Present -> Absent on the same day, does not repeat SMS or instructor alerts.
        /// A notification is recorded before it is sent, so it is never sent twice.
        /// </summary>
        public AttendanceSaveResult Save(AttendanceSheet sheet)
        {
            ArgumentNullException.ThrowIfNull(sheet);

            var records = sheet.Entries.Select(e => new AttendanceRecord
            {
                StudentID = e.StudentID,
                CourseID = sheet.Course.CourseID,
                AttendanceDate = sheet.Date,
                Status = e.Status ?? AttendanceStatus.Present
            }).ToList();

            var changes = _attendance.SaveAttendance(records);

            int courseId = sheet.Course.CourseID;

            bool alerted = AbsenceNotificationPlanner.ShouldAlertInstructor(changes)
                           && _notificationLog.TryRecordInstructorAlert(courseId, sheet.Date);
            if (alerted)
            {
                _notifications.SendInstructorAlert(new InstructorAlert(
                    sheet.Course.CourseName, sheet.Date, AbsenceNotificationPlanner.AbsentCount(changes)));
            }

            var studentsToNotify = AbsenceNotificationPlanner.StudentsToNotify(changes)
                .Where(id => _notificationLog.TryRecordStudentAbsence(courseId, sheet.Date, id))
                .ToList();
            if (studentsToNotify.Count > 0)
            {
                // One query for all absence totals; numbers come from the sheet already in memory.
                var absenceCounts = _attendance.GetAbsenceCountsByCourse(courseId);
                var numbersById = sheet.Entries.ToDictionary(e => e.StudentID, e => e.StudentNumber);

                foreach (int studentId in studentsToNotify)
                {
                    string number = numbersById.TryGetValue(studentId, out var n) ? n : studentId.ToString();
                    int absences = absenceCounts.TryGetValue(studentId, out var count) ? count : 0;
                    _notifications.SendStudentNotice(new StudentAbsenceNotice(number, AbsencePolicy.BuildStudentMessage(absences)));
                }
            }

            return new AttendanceSaveResult(records.Count, alerted, studentsToNotify.Count);
        }

        public List<AttendanceHistoryItem> GetHistory(int courseId, DateTime? date) =>
            _attendance.GetHistory(courseId, date?.Date);

        /// <summary>Absences the student may still have in the course (negative once the limit is passed).</summary>
        public int GetRemainingAbsenceRight(int studentId, int courseId) =>
            AbsencePolicy.RemainingAbsences(_attendance.GetAbsenceCountByStudentAndCourse(studentId, courseId));

        public bool IsFailedDueToAbsenteeism(int studentId, int courseId) =>
            AbsencePolicy.IsFailed(_attendance.GetAbsenceCountByStudentAndCourse(studentId, courseId));
    }
}
