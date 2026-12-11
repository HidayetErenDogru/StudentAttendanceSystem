using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Writes audit entries for the services. The acting user comes from the session unless
    /// given (sign-in attempts). Entries hold identifiers and short facts only: callers never
    /// pass passwords, hashes, recovery codes, names or phone numbers.
    /// </summary>
    public sealed class AuditTrail
    {
        /// <summary>Longest stored detail text; longer text is cut.</summary>
        public const int MaxDetails = 500;

        private readonly IAuditLogRepository _log;
        private readonly SessionContext _session;
        private readonly TimeProvider _clock;

        public AuditTrail(IAuditLogRepository log, SessionContext session, TimeProvider? clock = null)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _clock = clock ?? TimeProvider.System;
        }

        /// <summary>Records an action of the signed-in user (or of nobody, when no one is signed in).</summary>
        public AuditEntry Record(AuditAction action, AuditOutcome outcome, string? entityType = null, int? entityId = null, string? details = null)
        {
            var user = _session.User;
            return RecordFor(user?.UserID, user?.UserName, action, outcome, entityType, entityId, details);
        }

        /// <summary>Records an action of the given account (for sign-in attempts, before a session exists).</summary>
        public AuditEntry RecordFor(int? userId, string? userName, AuditAction action, AuditOutcome outcome,
            string? entityType = null, int? entityId = null, string? details = null)
        {
            var now = _clock.GetUtcNow().UtcDateTime;
            // Millisecond precision, as stored; the hash is computed from the stored text.
            now = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
            return _log.Append(new AuditRecord(now, userId, userName, action, outcome, entityType, entityId, Clean(details)));
        }

        /// <summary>The outcome of a service result.</summary>
        public static AuditOutcome OutcomeOf(ServiceResult result) =>
            result.Succeeded ? AuditOutcome.Success : AuditOutcome.Failure;

        /// <summary>Short reason of a failed result (its status, not the user's input).</summary>
        public static string? ReasonOf(ServiceResult result) =>
            result.Succeeded ? null : result.Status switch
            {
                ResultStatus.ValidationFailed => "Refused: invalid input",
                ResultStatus.Duplicate => "Refused: duplicate value",
                ResultStatus.NotFound => "Refused: record not found",
                _ => "Refused"
            };

        /// <summary>A list of IDs, e.g. "3, 7, 12" (at most 40, then "and 5 more").</summary>
        public static string Ids(IEnumerable<int> ids)
        {
            var list = ids.OrderBy(i => i).ToList();
            if (list.Count == 0) return "none";
            string shown = string.Join(", ", list.Take(40));
            return list.Count > 40 ? $"{shown} and {list.Count - 40} more" : shown;
        }

        private static string? Clean(string? details)
        {
            if (string.IsNullOrWhiteSpace(details)) return null;
            string text = string.Join(' ', details.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            return text.Length <= MaxDetails ? text : text[..(MaxDetails - 1)] + "…";
        }
    }
}
