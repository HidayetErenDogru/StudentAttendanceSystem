using System;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Backup files of the database.</summary>
    public interface IBackupRepository
    {
        BackupListing List();

        /// <exception cref="BackupException">The file can not be restored.</exception>
        BackupInfo Inspect(string path, string? recoveryKey);

        BackupInfo Create(BackupKind kind, DateTime nowUtc, string? destination);

        BackupInfo? CreateAutomaticIfDue(DateTime nowUtc, TimeSpan interval, int keep);

        /// <exception cref="BackupException">The file can not be restored; the database is unchanged.</exception>
        RestoreReport Restore(string path, DateTime nowUtc, string? recoveryKey);
    }

    public sealed class BackupRepository : IBackupRepository
    {
        public BackupListing List() => DatabaseBackup.List();

        public BackupInfo Inspect(string path, string? recoveryKey) => DatabaseBackup.Inspect(path, recoveryKey);

        public BackupInfo Create(BackupKind kind, DateTime nowUtc, string? destination) => DatabaseBackup.Create(kind, nowUtc, destination);

        public BackupInfo? CreateAutomaticIfDue(DateTime nowUtc, TimeSpan interval, int keep) =>
            DatabaseBackup.CreateAutomaticIfDue(nowUtc, interval, keep);

        public RestoreReport Restore(string path, DateTime nowUtc, string? recoveryKey) => DatabaseBackup.Restore(path, nowUtc, recoveryKey);
    }
}
