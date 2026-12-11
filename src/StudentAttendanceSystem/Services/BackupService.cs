using System;
using System.Globalization;
using System.IO;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Backing up and restoring the database: administrators only. Every backup and restore,
    /// and every failed attempt, is written to the audit log.
    /// </summary>
    public sealed class BackupService
    {
        /// <summary>An automatic backup is made at start-up when the newest one is at least this old.</summary>
        public static readonly TimeSpan AutomaticInterval = TimeSpan.FromDays(1);

        /// <summary>How many automatic backups are kept; manual backups are never deleted.</summary>
        public const int AutomaticBackupsKept = 10;

        private readonly IBackupRepository _backups;
        private readonly Authorizer _access;
        private readonly TimeProvider _clock;

        public BackupService(IBackupRepository backups, Authorizer access, TimeProvider? clock = null)
        {
            _backups = backups ?? throw new ArgumentNullException(nameof(backups));
            _access = access ?? throw new ArgumentNullException(nameof(access));
            _clock = clock ?? TimeProvider.System;
        }

        public BackupListing List()
        {
            _access.Require(Permission.ManageBackups);
            return _backups.List();
        }

        /// <summary>Checks a backup before restoring it (shows what it holds). Records nothing.</summary>
        /// <exception cref="BackupException">The file can not be restored.</exception>
        public BackupInfo Inspect(string path, string? recoveryKey = null)
        {
            _access.Require(Permission.ManageBackups);
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return _backups.Inspect(path, recoveryKey);
        }

        /// <summary>Backs up the database to the backup folder, or to <paramref name="destination"/>.</summary>
        public BackupInfo CreateBackup(string? destination = null)
        {
            _access.Require(Permission.ManageBackups);
            try
            {
                var info = _backups.Create(BackupKind.Manual, Now(), destination);
                _access.Audit.Record(AuditAction.BackupCreated, AuditOutcome.Success, "Database", null, Describe(info));
                return info;
            }
            catch (Exception ex) when (!IsFatal(ex))
            {
                _access.Audit.Record(AuditAction.BackupCreated, AuditOutcome.Failure, "Database", null, "Failed: " + AuditReason(ex));
                throw;
            }
        }

        /// <summary>
        /// Replaces the database with the backup. The current database is backed up first. The
        /// restore is recorded in the restored database's audit log; a failure in the current one.
        /// After a restore the signed-in user must sign in again: accounts may differ.
        /// </summary>
        /// <exception cref="BackupException">The backup can not be restored; nothing was changed.</exception>
        public RestoreReport Restore(string path, string? recoveryKey = null)
        {
            _access.Require(Permission.ManageBackups);
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            RestoreReport report;
            try
            {
                report = _backups.Restore(path, Now(), recoveryKey);
            }
            catch (Exception ex) when (!IsFatal(ex))
            {
                _access.Audit.Record(AuditAction.BackupRestored, AuditOutcome.Failure, "Database", null,
                    $"{Path.GetFileName(path)}: {AuditReason(ex)}");
                throw;
            }

            _access.Audit.Record(AuditAction.BackupRestored, AuditOutcome.Success, "Database", null,
                $"{Describe(report.Restored)}; database version {report.FromVersion} -> {report.ToVersion}; " +
                $"previous database saved as {report.SafetyBackup.FileName}");
            return report;
        }

        /// <summary>
        /// The daily automatic backup at start-up (before anyone signs in). A failure does not stop
        /// the application: it is recorded in the audit log and returned.
        /// </summary>
        public static AutomaticBackupResult RunAutomaticBackup(IBackupRepository backups, AuditTrail audit, TimeProvider? clock = null)
        {
            ArgumentNullException.ThrowIfNull(backups);
            ArgumentNullException.ThrowIfNull(audit);
            try
            {
                var info = backups.CreateAutomaticIfDue((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime, AutomaticInterval, AutomaticBackupsKept);
                if (info != null)
                    audit.RecordFor(null, null, AuditAction.BackupCreated, AuditOutcome.Success, "Database", null, Describe(info));
                return new AutomaticBackupResult(info, null);
            }
            catch (Exception ex) when (!IsFatal(ex))
            {
                audit.RecordFor(null, null, AuditAction.BackupCreated, AuditOutcome.Failure, "Database", null, "Automatic backup failed: " + AuditReason(ex));
                return new AutomaticBackupResult(null, ex.Message);
            }
        }

        /// <summary>
        /// What the audit log keeps of an error: its kind, never its message. A message may hold a full
        /// path, with the Windows user name in it, or text in the interface language, and the audit log
        /// is kept for years and stays English.
        /// </summary>
        internal static string AuditReason(Exception ex) =>
            ex is BackupException backup ? $"{nameof(BackupException)} ({backup.Problem})" : ex.GetType().Name;

        /// <summary>Errors that are recorded: everything except running out of memory and the like. Access refusals are recorded by the Authorizer.</summary>
        private static bool IsFatal(Exception ex) => ex is OutOfMemoryException or StackOverflowException or AccessDeniedException;

        private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

        private static string Describe(BackupInfo info) => string.Create(CultureInfo.InvariantCulture,
            $"{info.Kind}: {info.FileName} ({info.CreatedUtc:yyyy-MM-dd HH:mm} UTC, version {info.SchemaVersion}, " +
            $"{info.Rows("Students")} students, {info.Rows("Attendance")} attendance records)");
    }

    /// <summary>The automatic backup at start-up: the backup made (null if none was due) or why it failed.</summary>
    public sealed record AutomaticBackupResult(BackupInfo? Created, string? Error);
}
