using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// SMS simulation: nothing is sent to a phone and no window opens per message. The messages
    /// are kept in an in-memory outbox; the attendance screen shows one summary after each save.
    /// Replace this class to send real SMS or e-mail; the services do not need to change.
    /// </summary>
    public sealed class SimulatedNotificationSender : INotificationSender
    {
        private readonly List<string> _outbox = new();

        /// <summary>Every simulated message of this session, oldest first.</summary>
        public IReadOnlyList<string> Outbox => _outbox;

        public void SendInstructorAlert(InstructorAlert alert) => _outbox.Add(NotificationText.InstructorAlert(alert));

        public void SendStudentNotice(StudentAbsenceNotice notice) => _outbox.Add(NotificationText.StudentNotice(notice));
    }

    /// <summary>Texts of the simulated notifications and of their summary (English, culture independent).</summary>
    public static class NotificationText
    {
        public static string Date(DateTime date) => date.ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture);

        /// <summary>Only facts from the database: course, day and number of absent students.</summary>
        public static string InstructorAlert(InstructorAlert alert) =>
            NotificationMessages.InstructorAlertText(alert);

        public static string StudentNotice(StudentAbsenceNotice notice) =>
            string.IsNullOrEmpty(notice.FullName)
                ? $"SMS to {notice.StudentNumber}: {notice.Message}"
                : $"SMS to {notice.StudentNumber} ({notice.FullName}): {notice.Message}";

        /// <summary>One sentence describing what a save sent, e.g. "3 SMS messages and 1 instructor alert were sent (simulated)."</summary>
        public static string Headline(AttendanceSaveResult result)
        {
            var parts = new List<string>();
            if (result.StudentsNotified > 0)
                parts.Add($"{result.StudentsNotified} SMS {Plural(result.StudentsNotified, "message", "messages")}");
            if (result.InstructorAlerted)
                parts.Add("1 instructor alert");
            if (parts.Count == 0)
                return "No notifications were needed.";
            int total = result.StudentsNotified + (result.InstructorAlerted ? 1 : 0);
            if (result.Undelivered == 0)
                return $"{string.Join(" and ", parts)} {(total == 1 ? "was" : "were")} sent (simulated).";
            return $"{string.Join(" and ", parts)} {(total == 1 ? "was" : "were")} created. {result.Undelivered} could not be sent yet " +
                   $"and will be retried automatically (see Notifications).";
        }

        public static string Plural(int count, string one, string many) => count == 1 ? one : many;

        /// <summary>"8 present · 1 absent · 1 excused" for a list of statuses.</summary>
        public static string StatusCounts(IEnumerable<string?> statuses)
        {
            var list = statuses.Select(s => s ?? Models.AttendanceStatus.Present).ToList();
            return $"{list.Count(s => s == Models.AttendanceStatus.Present)} present · " +
                   $"{list.Count(s => s == Models.AttendanceStatus.Absent)} absent · " +
                   $"{list.Count(s => s == Models.AttendanceStatus.Excused)} excused";
        }
    }
}
