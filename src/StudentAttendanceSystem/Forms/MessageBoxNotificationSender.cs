using System.Globalization;
using System.Windows.Forms;
using StudentAttendanceSystem.Services;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Shows notifications as message boxes (the SMS is simulated). Replace this class to send
    /// real SMS or e-mail; the services do not need to change.
    /// </summary>
    public sealed class MessageBoxNotificationSender : INotificationSender
    {
        public void SendInstructorAlert(InstructorAlert alert)
        {
            MessageBox.Show(NotificationText.InstructorAlert(alert), "Instructor Alert",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        public void SendStudentNotice(StudentAbsenceNotice notice)
        {
            MessageBox.Show(NotificationText.StudentNotice(notice), "SMS Notification",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    /// <summary>The texts of the notification windows (kept apart so they can be tested).</summary>
    public static class NotificationText
    {
        /// <summary>Only facts from the database: course, day and number of absent students.</summary>
        public static string InstructorAlert(InstructorAlert alert) =>
            "Instructor Notification\n\n" +
            $"Course: {alert.CourseName}\n" +
            $"Date: {alert.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}\n" +
            $"Absent Students: {alert.AbsentCount}";

        public static string StudentNotice(StudentAbsenceNotice notice) =>
            $"Student Number: {notice.StudentNumber}\nMessage: {notice.Message}";
    }
}
