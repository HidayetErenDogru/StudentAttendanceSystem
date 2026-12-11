using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>What one round of sending did.</summary>
    public sealed record DispatchReport(int Sent, int WillRetry, int Failed, IReadOnlyList<long> SentIds, string? Error = null)
    {
        public static DispatchReport Empty { get; } = new(0, 0, 0, []);

        public int Attempted => Sent + WillRetry + Failed;
    }

    /// <summary>
    /// Sends the messages in the outbox. A message is marked as being sent before the attempt and
    /// as sent after it, so a crash in between sends it again later (at least once, never lost).
    /// A temporary failure is retried after 1, 5, 15 and 60 minutes; after <see cref="MaxAttempts"/>
    /// attempts, or at once for a permanent failure, the message is marked failed.
    /// </summary>
    public static class NotificationDispatcher
    {
        public const int MaxAttempts = 5;

        /// <summary>Wait before the 2nd, 3rd, 4th and 5th attempt.</summary>
        public static IReadOnlyList<TimeSpan> RetryDelays { get; } =
            [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];

        /// <summary>How long a message stays "sending" before another round may take it over.</summary>
        public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

        public const int BatchSize = 100;

        public static DispatchReport Dispatch(INotificationOutboxRepository outbox, INotificationSender sender, DateTime nowUtc,
            IReadOnlyCollection<long>? onlyIds = null)
        {
            ArgumentNullException.ThrowIfNull(outbox);
            ArgumentNullException.ThrowIfNull(sender);
            if (onlyIds is { Count: 0 }) return DispatchReport.Empty;

            int retry = 0, failed = 0;
            var sent = new List<long>();
            foreach (var message in outbox.ClaimDue(nowUtc, Lease, BatchSize, onlyIds))
            {
                try
                {
                    Send(sender, message);
                    outbox.MarkSent(message.OutboxID, nowUtc);
                    sent.Add(message.OutboxID);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    int attempts = message.Attempts + 1;
                    bool giveUp = (ex is NotificationDeliveryException { Permanent: true }) || attempts >= MaxAttempts;
                    DateTime? next = giveUp ? null : nowUtc + RetryDelays[Math.Min(attempts - 1, RetryDelays.Count - 1)];
                    outbox.MarkAttemptFailed(message.OutboxID, attempts, ex.Message, next);
                    if (giveUp) failed++; else retry++;
                }
            }
            return new DispatchReport(sent.Count, retry, failed, sent);
        }

        /// <summary>Turns the stored message back into what the sender receives.</summary>
        private static void Send(INotificationSender sender, OutboxMessage m)
        {
            if (m.Kind == NotificationKind.InstructorAlert)
                sender.SendInstructorAlert(new InstructorAlert(m.CourseName, m.AttendanceDate, m.Count));
            else
                sender.SendStudentNotice(new StudentAbsenceNotice(m.Recipient, m.Body, m.RecipientName, m.Count) { PhoneNumber = m.Address });
        }
    }
}
