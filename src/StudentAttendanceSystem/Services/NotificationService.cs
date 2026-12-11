using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// The notification outbox for administrators (see and manage it), and the background round
    /// that sends what is due, which runs for every signed-in user.
    /// </summary>
    public sealed class NotificationService
    {
        /// <summary>Most messages shown at once.</summary>
        public const int MaxResults = 500;

        /// <summary>Sent and cancelled messages are deleted after this time: they hold names, phone numbers and absences.</summary>
        public static readonly TimeSpan Retention = TimeSpan.FromDays(180);

        private readonly INotificationOutboxRepository _outbox;
        private readonly INotificationSender _sender;
        private readonly Authorizer _access;
        private readonly TimeProvider _clock;

        public NotificationService(INotificationOutboxRepository outbox, INotificationSender sender, Authorizer access, TimeProvider? clock = null)
        {
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _access = access ?? throw new ArgumentNullException(nameof(access));
            _clock = clock ?? TimeProvider.System;
        }

        private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

        public OutboxSummary Summary()
        {
            _access.Require(Permission.ManageNotifications);
            return _outbox.Summary();
        }

        public IReadOnlyList<OutboxMessage> List(OutboxStatus? status = null)
        {
            _access.Require(Permission.ManageNotifications);
            return _outbox.Query(status, MaxResults);
        }

        /// <summary>Sends every due message now (administrator's "Send now").</summary>
        public DispatchReport SendDueNow()
        {
            _access.Require(Permission.ManageNotifications);
            return NotificationDispatcher.Dispatch(_outbox, _sender, Now());
        }

        /// <summary>A failed or cancelled message is tried again from the start.</summary>
        public ServiceResult Retry(long outboxId)
        {
            _access.Require(Permission.ManageNotifications);
            if (!_outbox.Retry(outboxId, Now()))
            {
                _access.Audit.Record(AuditAction.NotificationRetried, AuditOutcome.Failure, "Notification", null, $"#{outboxId}: not failed or cancelled");
                return ServiceResult.NotFound(L.T("Only failed or cancelled messages can be retried. The list may be out of date: refresh it."));
            }
            _access.Audit.Record(AuditAction.NotificationRetried, AuditOutcome.Success, "Notification", null, $"#{outboxId}");
            return ServiceResult.Success();
        }

        /// <summary>A pending or failed message is not sent.</summary>
        public ServiceResult Cancel(long outboxId)
        {
            _access.Require(Permission.ManageNotifications);
            if (!_outbox.Cancel(outboxId))
            {
                _access.Audit.Record(AuditAction.NotificationCancelled, AuditOutcome.Failure, "Notification", null, $"#{outboxId}: not pending or failed");
                return ServiceResult.NotFound(L.T("Only pending or failed messages can be cancelled. The list may be out of date: refresh it."));
            }
            _access.Audit.Record(AuditAction.NotificationCancelled, AuditOutcome.Success, "Notification", null, $"#{outboxId}");
            return ServiceResult.Success();
        }

        /// <summary>
        /// The background round (every minute while the program runs, for any signed-in user): sends
        /// what is due and deletes old finished messages. It only sends messages that were already
        /// decided, so it needs no permission. Errors are returned, never thrown.
        /// </summary>
        public DispatchReport DispatchInBackground()
        {
            try
            {
                var now = Now();
                _outbox.PurgeFinishedBefore(now - Retention);
                return NotificationDispatcher.Dispatch(_outbox, _sender, now);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return DispatchReport.Empty with { Error = ex.Message };
            }
        }
    }
}
