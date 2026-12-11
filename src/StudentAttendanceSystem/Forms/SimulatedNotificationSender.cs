using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StudentAttendanceSystem.Localization;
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
        // Sent from the window's thread after saving and from a worker thread by the background round.
        private readonly List<string> _outbox = new();
        private readonly object _lock = new();

        /// <summary>Every simulated message of this session, oldest first (a copy).</summary>
        public IReadOnlyList<string> Outbox { get { lock (_lock) return _outbox.ToArray(); } }

        public void SendInstructorAlert(InstructorAlert alert) => Add(NotificationText.InstructorAlert(alert));

        public void SendStudentNotice(StudentAbsenceNotice notice) => Add(NotificationText.StudentNotice(notice));

        private void Add(string message) { lock (_lock) _outbox.Add(message); }
    }

    /// <summary>Texts of the simulated notifications and of their summary, in the language of the interface.</summary>
    public static class NotificationText
    {
        public static string Date(DateTime date) => L.Date(date);

        /// <summary>Only facts from the database: course, day and number of absent students.</summary>
        public static string InstructorAlert(InstructorAlert alert) =>
            NotificationMessages.InstructorAlertText(alert);

        public static string StudentNotice(StudentAbsenceNotice notice) =>
            string.IsNullOrEmpty(notice.FullName)
                ? L.F("SMS to {0}: {1}", notice.StudentNumber, notice.Message)
                : L.F("SMS to {0} ({1}): {2}", notice.StudentNumber, notice.FullName, notice.Message);

        /// <summary>One sentence describing what a save sent, e.g. "3 SMS messages and 1 instructor alert were sent (simulated)."</summary>
        public static string Headline(AttendanceSaveResult result)
        {
            int sms = result.StudentsNotified;
            if (sms == 0 && !result.InstructorAlerted)
                return L.T("No notifications were needed.");
            string what = sms > 0 && result.InstructorAlerted
                ? L.Plural(sms, "{0} SMS message and 1 instructor alert", "{0} SMS messages and 1 instructor alert")
                : sms > 0 ? L.Plural(sms, "{0} SMS message", "{0} SMS messages") : L.T("1 instructor alert");
            bool one = sms + (result.InstructorAlerted ? 1 : 0) == 1;
            if (result.Undelivered == 0)
                return L.F(one ? "{0} was sent (simulated)." : "{0} were sent (simulated).", what);
            return L.F(one ? "{0} was created." : "{0} were created.", what) + " " +
                   L.F("{0} could not be sent yet and will be retried automatically (see Notifications).", result.Undelivered);
        }

        public static string Plural(int count, string one, string many) => count == 1 ? one : many;

        /// <summary>"8 present · 1 absent · 1 excused" for a list of statuses.</summary>
        public static string StatusCounts(IEnumerable<string?> statuses)
        {
            var list = statuses.Select(s => s ?? Models.AttendanceStatus.Present).ToList();
            return L.F("{0} present · {1} absent · {2} excused", list.Count(s => s == Models.AttendanceStatus.Present),
                list.Count(s => s == Models.AttendanceStatus.Absent), list.Count(s => s == Models.AttendanceStatus.Excused));
        }
    }
}
