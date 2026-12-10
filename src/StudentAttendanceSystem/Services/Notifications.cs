using System;

namespace StudentAttendanceSystem.Services
{
    /// <summary>Alert for the instructor when a lesson reaches the absence threshold.</summary>
    public sealed record InstructorAlert(string CourseName, DateTime Date, int AbsentCount);

    /// <summary>Message for a student who was just recorded absent (simulated SMS).</summary>
    public sealed record StudentAbsenceNotice(string StudentNumber, string Message);

    /// <summary>
    /// Delivers notifications. The service layer decides WHAT to send and to whom;
    /// an implementation decides HOW (message box today, real SMS/e-mail later).
    /// </summary>
    public interface INotificationSender
    {
        void SendInstructorAlert(InstructorAlert alert);
        void SendStudentNotice(StudentAbsenceNotice notice);
    }
}
