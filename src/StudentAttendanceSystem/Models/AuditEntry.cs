using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StudentAttendanceSystem.Models
{
    /// <summary>What happened. Stored by name, so new actions can be added without changing old entries.</summary>
    public enum AuditAction
    {
        SignIn,
        SignOut,
        SessionLocked,
        SessionUnlocked,
        AccountLocked,
        FirstAdministratorCreated,
        PasswordChanged,
        PasswordRecovered,
        StudentCreated,
        StudentUpdated,
        StudentDeleted,
        CourseCreated,
        CourseUpdated,
        CourseDeleted,
        EnrollmentsChanged,
        AttendanceCreated,
        AttendanceChanged,
        UserCreated,
        UserUpdated,
        UserRoleChanged,
        UserActivated,
        UserDeactivated,
        UserPasswordReset,
        UserDeleted,
        CoursesAssigned,
        AccessDenied,
        AuditLogVerified,
        DatabaseEncrypted,
        DatabaseUnlockedWithRecoveryKey,
        RecoveryKeyViewed,
        RecoveryKeyConfirmed,
        BackupCreated,
        BackupRestored,
        NotificationRetried,
        NotificationCancelled,
        ReportExported
    }

    /// <summary>How it ended.</summary>
    public enum AuditOutcome
    {
        /// <summary>The action was carried out.</summary>
        Success,
        /// <summary>The action was attempted but refused by a rule or failed (wrong password, validation, not found).</summary>
        Failure,
        /// <summary>The user was not allowed to do it.</summary>
        Denied
    }

    /// <summary>
    /// A new audit entry before it is stored. Holds identifiers and short facts only: never
    /// passwords, password hashes, recovery codes or personal data such as names or phone numbers.
    /// </summary>
    public sealed record AuditRecord(
        DateTime OccurredAtUtc,
        int? UserID,
        string? UserName,
        AuditAction Action,
        AuditOutcome Outcome,
        string? EntityType,
        int? EntityID,
        string? Details);

    /// <summary>A stored audit entry, linked to the previous one by <see cref="Hash"/>.</summary>
    public sealed record AuditEntry(
        long AuditID,
        DateTime OccurredAtUtc,
        int? UserID,
        string? UserName,
        AuditAction Action,
        AuditOutcome Outcome,
        string? EntityType,
        int? EntityID,
        string? Details,
        string PreviousHash,
        string Hash)
    {
        /// <summary>"Course #4", or empty when the entry is not about one record.</summary>
        public string Record => EntityType == null ? "" : EntityID == null ? EntityType : $"{EntityType} #{EntityID}";
    }

    /// <summary>
    /// The hash chain of the audit log: every entry stores the SHA-256 of its own fields and the
    /// previous entry's hash, so changing, inserting or removing an entry in the middle breaks
    /// every hash after it.
    /// </summary>
    public static class AuditChain
    {
        public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

        /// <summary>The "previous hash" of the first entry.</summary>
        public static readonly string Genesis = new('0', 64);

        public static string Hash(long auditId, string previousHash, AuditRecord r)
        {
            // Fields are length-prefixed, so no text can be crafted to collide with other fields.
            var text = new StringBuilder();
            void Add(string? value) => text.Append(value == null ? "-1:" : $"{value.Length}:{value}").Append('|');
            Add(auditId.ToString(CultureInfo.InvariantCulture));
            Add(previousHash);
            Add(r.OccurredAtUtc.ToString(TimeFormat, CultureInfo.InvariantCulture));
            Add(r.UserID?.ToString(CultureInfo.InvariantCulture));
            Add(r.UserName);
            Add(r.Action.ToString());
            Add(r.Outcome.ToString());
            Add(r.EntityType);
            Add(r.EntityID?.ToString(CultureInfo.InvariantCulture));
            Add(r.Details);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        public static string Hash(AuditEntry e) =>
            Hash(e.AuditID, e.PreviousHash, new AuditRecord(e.OccurredAtUtc, e.UserID, e.UserName, e.Action, e.Outcome, e.EntityType, e.EntityID, e.Details));
    }
}
