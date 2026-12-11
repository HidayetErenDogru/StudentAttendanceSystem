using System;
using System.Collections.Generic;

namespace StudentAttendanceSystem.Models
{
    /// <summary>How a backup came to be.</summary>
    public enum BackupKind
    {
        /// <summary>Made by an administrator.</summary>
        Manual,
        /// <summary>Made by the application once a day at start-up.</summary>
        Automatic,
        /// <summary>The database as it was just before a restore replaced it.</summary>
        BeforeRestore
    }

    /// <summary>Why a backup file can not be used.</summary>
    public enum BackupProblem
    {
        NotFound,
        /// <summary>Encrypted with another database's key: its recovery key is needed.</summary>
        NeedsRecoveryKey,
        /// <summary>The recovery key given does not open it.</summary>
        WrongRecoveryKey,
        /// <summary>Not an SQLite database, or damaged.</summary>
        Damaged,
        /// <summary>An SQLite database, but not one of this application.</summary>
        NotThisApplication,
        /// <summary>Made by a newer version of the application.</summary>
        NewerVersion
    }

    /// <summary>A backup file that was checked: it opens and passes SQLite's integrity check.</summary>
    public sealed record BackupInfo(
        string Path,
        BackupKind Kind,
        DateTime CreatedUtc,
        long SizeBytes,
        int SchemaVersion,
        bool Encrypted,
        IReadOnlyDictionary<string, long> RowCounts)
    {
        public string FileName => System.IO.Path.GetFileName(Path);

        public long Rows(string table) => RowCounts.TryGetValue(table, out long n) ? n : 0;
    }

    /// <summary>A backup file in the backup folder that could not be checked.</summary>
    public sealed record UnusableBackup(string Path, BackupProblem Problem, string Message)
    {
        public string FileName => System.IO.Path.GetFileName(Path);
    }

    /// <summary>The backups folder: what can be restored, and what can not.</summary>
    public sealed record BackupListing(string Folder, IReadOnlyList<BackupInfo> Backups, IReadOnlyList<UnusableBackup> Unusable);

    /// <summary>A restore that was carried out.</summary>
    public sealed record RestoreReport(BackupInfo Restored, BackupInfo SafetyBackup, int FromVersion, int ToVersion);

    /// <summary>The backup can not be used; nothing was changed.</summary>
    public sealed class BackupException : Exception
    {
        public BackupException(BackupProblem problem, string message, Exception? inner = null) : base(message, inner) => Problem = problem;

        public BackupProblem Problem { get; }
    }
}
