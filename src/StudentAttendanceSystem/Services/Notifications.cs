using System;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Alert for the instructor when a lesson reaches the absence threshold.</summary>
    public sealed record InstructorAlert(string CourseName, DateTime Date, int AbsentCount);

    /// <summary>Message for a student who was just recorded absent (simulated SMS).</summary>
    public sealed record StudentAbsenceNotice(string StudentNumber, string Message, string FullName = "", int Absences = 0)
    {
        /// <summary>The student's phone number, if known (a real SMS gateway needs it; the simulation does not).</summary>
        public string? PhoneNumber { get; init; }
    }

    /// <summary>
    /// Delivers notifications. The service layer decides WHAT to send and to whom;
    /// an implementation decides HOW (simulated today, real SMS/e-mail later).
    /// </summary>
    public interface INotificationSender
    {
        void SendInstructorAlert(InstructorAlert alert);
        void SendStudentNotice(StudentAbsenceNotice notice);
    }
}

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// A delivery that did not work. <see cref="Permanent"/> means trying again will not help
    /// (for example no phone number, or a number the gateway rejects); otherwise it is retried.
    /// </summary>
    public sealed class NotificationDeliveryException : Exception
    {
        public NotificationDeliveryException(string message, bool permanent, Exception? inner = null) : base(message, inner) => Permanent = permanent;

        public bool Permanent { get; }
    }

    /// <summary>The texts that are sent (English, culture independent).</summary>
    public static class NotificationMessages
    {
        /// <summary>Only facts from the database: course, day and number of absent students.</summary>
        public static string InstructorAlertText(InstructorAlert alert) =>
            $"Instructor alert: {alert.AbsentCount} {(alert.AbsentCount == 1 ? "student was" : "students were")} absent " +
            $"from {alert.CourseName} on {alert.Date.ToString("ddd, dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}.";
    }
}
