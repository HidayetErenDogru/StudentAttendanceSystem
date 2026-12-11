using System;

namespace StudentAttendanceSystem.Models
{
    public enum NotificationKind
    {
        /// <summary>SMS to a student after a new absence.</summary>
        StudentAbsence,
        /// <summary>Alert to the instructor when a lesson reaches the absence threshold.</summary>
        InstructorAlert
    }

    /// <summary>Where a message is in its delivery.</summary>
    public enum OutboxStatus
    {
        /// <summary>Waiting to be sent (first try, or a retry after a temporary failure).</summary>
        Pending,
        /// <summary>Being sent right now. If the program stops here, it is sent again later.</summary>
        Sending,
        Sent,
        /// <summary>Given up: a permanent error, or every attempt failed. An administrator can retry it.</summary>
        Failed,
        /// <summary>An administrator decided not to send it.</summary>
        Cancelled
    }

    /// <summary>A notification to put in the outbox.</summary>
    public sealed record NewOutboxMessage(
        NotificationKind Kind,
        int CourseID,
        string CourseName,
        DateTime AttendanceDate,
        int? StudentID,
        string Recipient,
        string RecipientName,
        string? Address,
        string Body,
        int Count);

    /// <summary>A notification in the outbox. Times are UTC.</summary>
    public sealed record OutboxMessage(
        long OutboxID,
        NotificationKind Kind,
        int CourseID,
        string CourseName,
        DateTime AttendanceDate,
        int? StudentID,
        string Recipient,
        string RecipientName,
        string? Address,
        string Body,
        int Count,
        OutboxStatus Status,
        int Attempts,
        DateTime CreatedUtc,
        DateTime? NextAttemptUtc,
        DateTime? SentUtc,
        string? LastError);

    /// <summary>How many messages are in each state.</summary>
    public sealed record OutboxSummary(int Pending, int Sending, int Sent, int Failed, int Cancelled)
    {
        public int Waiting => Pending + Sending;
    }
}
