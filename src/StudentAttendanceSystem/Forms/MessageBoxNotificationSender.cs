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
            MessageBox.Show(
                $"Instructor Notification\n\n" +
                $"Course: {alert.CourseName}\n" +
                $"Date: {alert.Date:dd.MM.yyyy}\n" +
                $"Absent Students: {alert.AbsentCount}",
                "Instructor Alert",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        public void SendStudentNotice(StudentAbsenceNotice notice)
        {
            MessageBox.Show(
                $"Student Number: {notice.StudentNumber}\nMessage: {notice.Message}",
                "SMS Notification",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
    }
}
