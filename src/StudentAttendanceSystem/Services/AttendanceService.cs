using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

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
        private readonly INotificationOutboxRepository _outbox;
        private readonly INotificationSender _notifications;
        private readonly Authorizer _access;
        private readonly TimeProvider _clock;

        public AttendanceService(
            IEnrollmentRepository enrollments,
            IAttendanceRepository attendance,
            INotificationOutboxRepository outbox,
            INotificationSender notifications,
            Authorizer access,
            TimeProvider? clock = null)
        {
            _enrollments = enrollments ?? throw new ArgumentNullException(nameof(enrollments));
            _attendance = attendance ?? throw new ArgumentNullException(nameof(attendance));
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
            _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
            _access = access ?? throw new ArgumentNullException(nameof(access));
            _clock = clock ?? TimeProvider.System;
        }

        /// <summary>
        /// The students enrolled in the course for a lesson. Statuses already saved for that course
        /// and day are pre-filled, so saving again updates them instead of resetting everybody to "Present".
        /// </summary>
        public AttendanceSheet LoadSheet(Course course, DateTime date)
        {
            ArgumentNullException.ThrowIfNull(course);
            _access.RequireCourse(Permission.TakeAttendance, course.CourseID);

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
        /// Each notification is created at most once per lesson: saving again, or marking a student
        /// Absent -> Present -> Absent on the same day, does not repeat SMS or instructor alerts.
        /// Notifications go through the outbox: recorded first, then sent, and retried if sending fails.
        /// </summary>
        public AttendanceSaveResult Save(AttendanceSheet sheet)
        {
            ArgumentNullException.ThrowIfNull(sheet);
            var user = _access.RequireCourse(Permission.TakeAttendance, sheet.Course.CourseID);
            // The page only offers the three statuses; anything else is a programming error and saves nothing.
            if (sheet.Entries.FirstOrDefault(e => e.Status != null && !AttendanceStatus.All.Contains(e.Status)) is { } invalid)
                throw new ArgumentException(
                    $"Unknown attendance status \"{invalid.Status}\" for student {invalid.StudentID}. Use Present, Absent or Excused.", nameof(sheet));
            if (_access.CourseScope(user) != null)
            {
                // Instructors may only record students of the lesson: enrolled, or already on its saved sheet.
                var allowed = _enrollments.GetEnrolledStudentIds(sheet.Course.CourseID);
                allowed.UnionWith(_attendance.GetStatusesByCourseAndDate(sheet.Course.CourseID, sheet.Date).Keys);
                if (sheet.Entries.Any(e => !allowed.Contains(e.StudentID)))
                    throw new AccessDeniedException(L.T("The sheet contains students who do not take this course."));
            }

            var records = sheet.Entries.Select(e => new AttendanceRecord
            {
                StudentID = e.StudentID,
                CourseID = sheet.Course.CourseID,
                AttendanceDate = sheet.Date,
                Status = e.Status ?? AttendanceStatus.Present
            }).ToList();

            var changes = _attendance.SaveAttendance(records);
            AuditChanges(sheet, changes);

            int courseId = sheet.Course.CourseID;
            var now = _clock.GetUtcNow().UtcDateTime;
            var queued = new List<long>();

            InstructorAlert? alert = null;
            if (AbsenceNotificationPlanner.ShouldAlertInstructor(changes))
            {
                var candidate = new InstructorAlert(sheet.Course.CourseName, sheet.Date, AbsenceNotificationPlanner.AbsentCount(changes));
                string instructor = string.IsNullOrWhiteSpace(sheet.Course.InstructorName) ? L.T("Course instructor") : sheet.Course.InstructorName!;
                long? id = _outbox.EnqueueOnce(new NewOutboxMessage(NotificationKind.InstructorAlert, courseId, sheet.Course.CourseName,
                    sheet.Date, null, instructor, instructor, null, NotificationMessages.InstructorAlertText(candidate), candidate.AbsentCount), now);
                if (id is long alertId)
                {
                    alert = candidate;
                    queued.Add(alertId);
                }
            }

            var notices = new List<StudentAbsenceNotice>();
            var studentsToNotify = AbsenceNotificationPlanner.StudentsToNotify(changes);
            if (studentsToNotify.Count > 0)
            {
                // One query for all absence totals and one for the phone numbers; names come from the sheet.
                var absenceCounts = _attendance.GetAbsenceCountsByCourse(courseId);
                var phones = _enrollments.GetStudentsByCourse(courseId).ToDictionary(s => s.StudentID, s => s.PhoneNumber);
                var entriesById = sheet.Entries.ToDictionary(e => e.StudentID);

                foreach (int studentId in studentsToNotify)
                {
                    entriesById.TryGetValue(studentId, out var entry);
                    int absences = absenceCounts.TryGetValue(studentId, out var count) ? count : 0;
                    phones.TryGetValue(studentId, out var phone);
                    var notice = new StudentAbsenceNotice(
                        entry?.StudentNumber ?? studentId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        AbsencePolicy.BuildStudentMessage(absences),
                        entry?.FullName ?? "",
                        absences) { PhoneNumber = string.IsNullOrWhiteSpace(phone) ? null : phone };

                    long? id = _outbox.EnqueueOnce(new NewOutboxMessage(NotificationKind.StudentAbsence, courseId, sheet.Course.CourseName,
                        sheet.Date, studentId, notice.StudentNumber, notice.FullName, notice.PhoneNumber, notice.Message, absences), now);
                    if (id is long noticeId)
                    {
                        notices.Add(notice);
                        queued.Add(noticeId);
                    }
                }
            }

            // Send this lesson's messages now, so the summary can tell what was delivered. What fails
            // stays in the outbox and is retried later.
            // The attendance is already saved: a failure here must not report the save as failed.
            int delivered;
            try { delivered = NotificationDispatcher.Dispatch(_outbox, _notifications, now, queued).Sent; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { delivered = 0; }
            return new AttendanceSaveResult(records.Count, alert, notices) { Undelivered = queued.Count - delivered };
        }

        /// <summary>
        /// One entry for the records added and one for the records whose status changed, with
        /// student IDs and statuses only. Saving an unchanged sheet again records nothing.
        /// </summary>
        private void AuditChanges(AttendanceSheet sheet, List<AttendanceChange> changes)
        {
            string day = sheet.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var created = changes.Where(c => c.PreviousStatus == null).ToList();
            var changed = changes.Where(c => c.PreviousStatus != null && c.PreviousStatus != c.NewStatus).ToList();
            if (created.Count > 0)
                _access.Audit.Record(AuditAction.AttendanceCreated, AuditOutcome.Success, "Course", sheet.Course.CourseID,
                    $"Lesson {day}: {created.Count} {(created.Count == 1 ? "record" : "records")} " +
                    $"({created.Count(c => c.NewStatus == AttendanceStatus.Present)} present, {created.Count(c => c.NewStatus == AttendanceStatus.Absent)} absent, {created.Count(c => c.NewStatus == AttendanceStatus.Excused)} excused)");
            if (changed.Count > 0)
                _access.Audit.Record(AuditAction.AttendanceChanged, AuditOutcome.Success, "Course", sheet.Course.CourseID,
                    $"Lesson {day}: " + string.Join(", ", changed.OrderBy(c => c.StudentID).Take(30)
                        .Select(c => $"student {c.StudentID} {c.PreviousStatus} to {c.NewStatus}")) +
                    (changed.Count > 30 ? $" and {changed.Count - 30} more" : ""));
        }

        public List<AttendanceHistoryItem> GetHistory(int courseId, DateTime? date)
        {
            _access.RequireCourse(Permission.ViewHistory, courseId);
            return _attendance.GetHistory(courseId, date?.Date);
        }

        /// <summary>Absences the student may still have in the course (negative once the limit is passed).</summary>
        public int GetRemainingAbsenceRight(int studentId, int courseId)
        {
            _access.RequireCourse(Permission.ViewHistory, courseId);
            return AbsencePolicy.RemainingAbsences(_attendance.GetAbsenceCountByStudentAndCourse(studentId, courseId));
        }

        public bool IsFailedDueToAbsenteeism(int studentId, int courseId)
        {
            _access.RequireCourse(Permission.ViewHistory, courseId);
            return AbsencePolicy.IsFailed(_attendance.GetAbsenceCountByStudentAndCourse(studentId, courseId));
        }
    }
}
