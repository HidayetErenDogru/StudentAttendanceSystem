using System;
using System.Collections.Generic;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// A search of the audit log. Dates are whole UTC days and both ends are included; empty
    /// values do not filter.
    /// </summary>
    public sealed record AuditQuery(
        DateTime? FromUtcDate = null,
        DateTime? ToUtcDate = null,
        string? UserName = null,
        AuditAction? Action = null,
        AuditOutcome? Outcome = null,
        string? Text = null);

    /// <summary>The newest matching entries and how many match in total.</summary>
    public sealed record AuditSearchResult(IReadOnlyList<AuditEntry> Entries, int TotalCount)
    {
        public bool IsTruncated => Entries.Count < TotalCount;
    }

    /// <summary>The result of checking the hash chain.</summary>
    public sealed record AuditIntegrityResult(bool IsIntact, int CheckedEntries, long? FirstBrokenAuditID, string Message);

    /// <summary>
    /// Reading the audit log: administrators only. There is no way to change or delete an
    /// entry through the application.
    /// </summary>
    public sealed class AuditLogService
    {
        /// <summary>Most entries shown at once; narrow the filters to see older ones.</summary>
        public const int MaxResults = 500;

        private readonly IAuditLogRepository _log;
        private readonly Authorizer _access;

        public AuditLogService(IAuditLogRepository log, Authorizer access)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _access = access ?? throw new ArgumentNullException(nameof(access));
        }

        public AuditSearchResult Search(AuditQuery query)
        {
            _access.Require(Permission.ViewAuditLog);
            ArgumentNullException.ThrowIfNull(query);
            var filter = new AuditFilter(
                query.FromUtcDate is DateTime from ? DateTime.SpecifyKind(from.Date, DateTimeKind.Utc) : null,
                query.ToUtcDate is DateTime to ? DateTime.SpecifyKind(to.Date.AddDays(1), DateTimeKind.Utc) : null,
                string.IsNullOrWhiteSpace(query.UserName) ? null : query.UserName.Trim(),
                query.Action,
                query.Outcome,
                string.IsNullOrWhiteSpace(query.Text) ? null : query.Text.Trim());
            if (filter.FromUtc >= filter.ToUtc) return new AuditSearchResult([], 0);
            return new AuditSearchResult(_log.Query(filter, MaxResults), _log.Count(filter));
        }

        /// <summary>User names that appear in the log, for the user filter.</summary>
        public List<string> GetUserNames()
        {
            _access.Require(Permission.ViewAuditLog);
            return _log.GetUserNames();
        }

        /// <summary>
        /// Recomputes every entry's hash. A change, insertion or removal made outside the
        /// application (directly in the database file) breaks the chain from that entry on.
        /// The check itself is recorded.
        /// </summary>
        public AuditIntegrityResult VerifyIntegrity()
        {
            _access.Require(Permission.ViewAuditLog);
            int count = 0;
            long expectedId = 1;
            string previous = AuditChain.Genesis;
            AuditIntegrityResult? result = null;
            foreach (var entry in _log.ReadAll())
            {
                string? problem =
                    entry.AuditID != expectedId ? (entry.AuditID > expectedId ? L.T("an entry is missing before it") : L.T("the numbering is wrong"))
                    : entry.PreviousHash != previous ? L.T("it does not follow the previous entry")
                    : AuditChain.Hash(entry) != entry.Hash ? L.T("its content was changed")
                    : null;
                if (problem != null)
                {
                    result = new AuditIntegrityResult(false, count, entry.AuditID,
                        L.F("The audit log was changed outside the application: at entry #{0}, {1}.", entry.AuditID, problem));
                    break;
                }
                count++;
                expectedId++;
                previous = entry.Hash;
            }
            result ??= new AuditIntegrityResult(true, count, null,
                L.Plural(count, "All {0} entry is intact.", "All {0} entries are intact."));

            // Recorded after the check, so the check's own entry is not part of what it checked.
            _access.Audit.Record(AuditAction.AuditLogVerified, result.IsIntact ? AuditOutcome.Success : AuditOutcome.Failure,
                result.FirstBrokenAuditID == null ? null : "Audit", (int?)result.FirstBrokenAuditID,
                result.IsIntact ? $"{count} entries intact" : $"Chain broken; {count} entries intact before it");
            return result;
        }
    }
}
