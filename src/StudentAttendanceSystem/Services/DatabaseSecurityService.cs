using System;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// The database recovery key: administrators only. The recovery key opens the encrypted
    /// database on another computer or after Windows was reinstalled, so it is shown only to
    /// administrators, and every time it is shown that is written to the audit log.
    /// </summary>
    public sealed class DatabaseSecurityService
    {
        private readonly IDatabaseKeyRepository _keys;
        private readonly Authorizer _access;

        public DatabaseSecurityService(IDatabaseKeyRepository keys, Authorizer access)
        {
            _keys = keys ?? throw new ArgumentNullException(nameof(keys));
            _access = access ?? throw new ArgumentNullException(nameof(access));
        }

        /// <summary>True if the signed-in user may see the recovery key. Records nothing.</summary>
        public bool CanManage => _access.Can(Permission.ManageDatabaseSecurity);

        /// <summary>
        /// True if an administrator is signed in and nobody has yet confirmed storing the recovery
        /// key. Instructors are never asked (and no refusal is recorded for them).
        /// </summary>
        public bool RecoveryKeyNeedsConfirmation() => CanManage && !_keys.IsRecoveryKeyConfirmed();

        /// <summary>The recovery key, for an administrator. Showing it is recorded in the audit log (the key is not).</summary>
        public string RevealRecoveryKey()
        {
            _access.Require(Permission.ManageDatabaseSecurity);
            string key = _keys.GetRecoveryKey();
            _access.Audit.Record(AuditAction.RecoveryKeyViewed, AuditOutcome.Success, "Database");
            return key;
        }

        /// <summary>The administrator confirmed that the recovery key is stored in a safe place.</summary>
        public void ConfirmRecoveryKeyStored()
        {
            _access.Require(Permission.ManageDatabaseSecurity);
            _keys.ConfirmRecoveryKey();
            _access.Audit.Record(AuditAction.RecoveryKeyConfirmed, AuditOutcome.Success, "Database");
        }

        /// <summary>
        /// Records what happened to the database file at start-up, before anyone signed in:
        /// encrypting a database left unencrypted by an earlier version, and opening it with the recovery key.
        /// </summary>
        public static void RecordStartup(AuditTrail audit, bool encryptedExistingDatabase, int encryptedBackups, bool unlockedWithRecoveryKey)
        {
            ArgumentNullException.ThrowIfNull(audit);
            if (encryptedExistingDatabase || encryptedBackups > 0)
                audit.RecordFor(null, null, AuditAction.DatabaseEncrypted, AuditOutcome.Success, "Database", null,
                    $"Database file: {(encryptedExistingDatabase ? "encrypted" : "already encrypted")}; backups encrypted: {encryptedBackups}");
            if (unlockedWithRecoveryKey)
                audit.RecordFor(null, null, AuditAction.DatabaseUnlockedWithRecoveryKey, AuditOutcome.Success, "Database", null,
                    "The key for this computer was restored from the recovery key");
        }
    }
}
