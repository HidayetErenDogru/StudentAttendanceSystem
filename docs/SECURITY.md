# Security

This document describes the application's security mechanisms and, just as importantly, what
they do **not** protect against. The application is a local, single-computer desktop program
with an SQLite database file; every statement below should be read with that in mind.

## Accounts and sign-in

- Passwords and recovery codes are stored only as salted PBKDF2-SHA256 hashes. No password is
  written in the source code; the first administrator is created on first start.
- Five failed attempts lock an account for 15 minutes. Unknown user names take as long to reject
  as wrong passwords, and inactive accounts get the same message, so neither can be probed.
  A locked account takes as long to answer too. Its message does say that the account is locked
  (so its owner knows why signing in fails), which tells that the user name exists; and anyone
  who knows a user name can lock that account for 15 minutes. Both are accepted for a local
  application, where trying names already requires sitting at the computer.
- After 15 minutes without keyboard or mouse input the session locks: the pages and the menu are
  hidden, every service refuses until the user enters their password again, and wrong passwords
  count towards the same lockout. Signing out from the lock window discards unsaved changes,
  because whoever is at the computer has not proved who they are. Notifications already queued
  are still sent while the session is locked.

## Roles and permissions

- **Administrator**: everything. **Instructor**: the dashboard, students and attendance of the
  courses assigned to them, read only except for taking attendance.
- Permissions are enforced in the service layer, not only by hiding menu items. Every check
  reads the account from the database again, so deactivating or demoting a user takes effect at
  their next action. The same check refuses everything while the account still has a temporary
  password (a new account, or a password reset by an administrator), so the password must be
  changed before anything else is possible, with or without the sign-in window.
- The last active administrator can not be demoted, deactivated or deleted (service rule and
  database trigger).
- Only administrators can see the database recovery key (permission `ManageDatabaseSecurity`).
- Reports (permission `ExportReports`): administrators report on every course, instructors on
  their own courses only; asking for another course is refused and audited as `AccessDenied`.
- Only administrators can see and manage the notification outbox (permission `ManageNotifications`).
  It holds student names, phone numbers and absence messages; sent and cancelled messages are
  deleted after 180 days, failed and waiting ones are kept until an administrator handles them.

## Database encryption

The database file `attendance.db` is encrypted with
[SQLite3 Multiple Ciphers](https://utelle.github.io/SQLite3MultipleCiphers/) (cipher
ChaCha20-Poly1305). Without the key the file can not be read: it does not even start with the
SQLite header, and no names, numbers or table definitions appear in it.

| | |
|---|---|
| Key | 256 random bits (`RandomNumberGenerator`), one per database, used directly as a raw key (no password, no key derivation) |
| Where the key is kept | `attendance.db.key` next to the database: JSON holding the key **protected by Windows DPAPI** with the computer's key (`LocalMachine` scope) and application-specific entropy. The key never appears there in clear text |
| Recovery key | The same key in 11 groups of five characters (Crockford base32, no I, L, O or U, with a 15-bit checksum that catches typing mistakes). Shown to administrators only |
| Integrity | Every page carries a Poly1305 tag: a changed byte is reported as an error, not read silently |
| Backups | Schema-upgrade backups (`*.bak`) are copied with the same key, so they are encrypted too |

**Start-up.** A new database is created encrypted. A database left unencrypted by an earlier
version is encrypted on the first start: the key file is written first, the work is done on a
copy (`PRAGMA rekey`), the copy is checked (`integrity_check` and the row count of every table)
and only then replaces the original. If anything fails, the original is left untouched and
the next start tries again. Unencrypted `*.bak` files next to the database are encrypted the
same way. Both events are written to the audit log.

**Recovery key.** After signing in, an administrator is shown the recovery key until one
confirms that it is stored ("Remind me later" is possible); it can be shown again from the
*Backup* page. Every display is recorded in the audit log, the key itself never is.
Instructors can not see it. The *Copy* button (and Ctrl+C in the key box) marks the copy so that
Windows keeps it out of the clipboard history (Win+V) and does not sync it to other devices,
and clears the clipboard after 60 seconds unless something else was copied meanwhile; recovery
codes and temporary passwords are copied the same way.

**Another computer.** DPAPI ties the key file to this computer. When the database is moved to
another computer, Windows is reinstalled or the key file is lost, the application starts with
*Unlock the database* and asks for the recovery key; with the right one it stores the key for
the new computer. A missing, unreadable or wrong key never leads to a new key or an empty
database: the application refuses to open the file instead.

### What encryption does not protect against

1. **Anyone who can use this computer.** `LocalMachine` scope (chosen so that every Windows
   account on the computer can run the program) means that *any* program running on this
   computer, under any account, can unprotect the key file. Encryption protects copies of the
   database taken elsewhere (a stolen disk or laptop backup, a file sent by mistake, a copy on a
   USB stick) – not the database on the computer itself. NTFS permissions on the folder remain
   the protection there.
2. **Administrators of the computer and malware running as the user** can read the key from the
   key file or from the memory of the running program.
3. **The recovery key is the master key.** Whoever has it and a copy of the database can read
   everything. Keep it away from the computer (printed in a safe, or in a password manager).
   It can not be changed from the application (re-keying is not implemented); if it leaks,
   export the data and start a new database.
4. **Old unencrypted copies.** Encrypting an existing database does not erase copies made
   before (older backups elsewhere, and file contents that SSDs or the file system may keep in
   freed sectors).
5. **Files that are not the database.** `preferences.json` (theme only) is not encrypted, and
   anything copied out of the program (screenshots, text pasted elsewhere) is outside its control.
   Secrets are copied privately (see *Recovery key*), but a program running on the computer can
   still read the clipboard while they are on it.

## Backup and restore

Administrators back up and restore the database on the *Backup* page (permission
`ManageBackups`; instructors do not see the page).

- **What a backup is:** a copy of the whole database made with SQLite's online backup API,
  encrypted with the database's key, in `Data\Backups\attendance-{UTC time}.backup`
  (or a file the administrator chooses). Each backup is written to a temporary file, checked
  (`integrity_check` and the row count of every table) and only then given its name. A
  generated name never replaces an existing file. A chosen file must end in `.backup`, so a
  backup can never replace the key file, the preferences or another document.
- **Automatic backups:** at start-up and, while the program is open, at the hourly check, when
  the newest automatic backup is at least a day old;
  the newest 10 are kept, manual backups are never deleted. A failure does not stop the
  application and is recorded in the audit log.
- **Checking before restoring:** a file must open, pass the integrity check, contain the
  application's tables and not come from a newer version. A backup encrypted with another
  database's key (another installation) needs that database's recovery key; the restored data
  is then encrypted with this database's key. An unencrypted copy from an earlier version can
  be restored and is encrypted and upgraded.
- **Restoring:** after a confirmation that names what the backup holds, the current database
  is backed up (`-before-restore`), the backup is copied to a temporary file and checked again,
  and only then replaces the database in one step. A refused or failed restore changes no data.
  The user is signed out afterwards, because accounts may differ.
- **Audit:** backups and restores, and failed attempts, are recorded. The restore entry is
  written into the restored database's log and names the backup and the before-restore copy.

Limits:

1. **Restoring replaces the audit log too.** Entries written after the backup are only in the
   before-restore copy. Restoring is an administrator's right, so an administrator can use it
   to roll the log back; the before-restore copy keeps the evidence as long as it is kept.
2. **Backups in `Data\Backups` are on the same disk.** They protect against mistakes, not
   against a disk failure, theft or ransomware: copy backups to another drive regularly.
3. **Backups are only as safe as the key.** Anyone with a backup and the recovery key can read
   it; on this computer, any program can (see [Database encryption](#database-encryption)).
4. **One copy per database.** A second copy started from the same folder, by any Windows user,
   says that the application is already open and closes, so a restore can not replace the
   database under another copy. Copies in different folders use different databases.

## Audit log

### What is recorded

| Area | Actions |
|---|---|
| Sign-in | successful and failed sign-ins (wrong password, unknown user, inactive or locked account), lockouts, session locked after inactivity and unlocked (or not), sign-out |
| Passwords | first administrator setup, password change, recovery with the recovery code, reset by an administrator |
| Data | students, courses: created, updated (names of the changed fields), deleted; enrollments: students added and removed |
| Attendance | records created (counts per status) and statuses changed (student ID, old and new status) |
| Users | created, updated, role changed, activated, deactivated, password reset, deleted, courses assigned |
| Notifications | an administrator retried or cancelled a message (outbox ID) |
| Reports | every export: report, format, number of rows, period and course ID (never names or the file path) |
| Access | every refused permission check (`AccessDenied`), with the permission and the course concerned |
| The log | each integrity check and its result |

Every entry holds the **user ID** and user name of the actor (empty when nobody was signed in),
the **action**, the **UTC date and time** (millisecond precision, ISO 8601), the **type and ID of
the record** concerned and the **result**: `Success`, `Failure` (refused by a rule, wrong
password, invalid input) or `Denied` (no permission). Failed attempts are recorded as well as
successful ones.

### What is never recorded

- Passwords, password hashes, recovery codes and temporary passwords, including wrong ones.
- The user name typed in a failed sign-in for an **unknown** account: it is often a password
  typed into the wrong field. Only "Unknown user name" is stored.
- Personal data of students and users: names, phone numbers and departments. Updates list the
  *names* of the changed fields ("Changed: full name, phone number"), never their values.
  Records are identified by their database ID.
- Error messages of failed backups and restores: they can contain a full path with the Windows
  user name, or text in the interface language. Only the kind of error is stored
  ("Failed: UnauthorizedAccessException", "BackupException (Damaged)").

Automated tests sign in, change and recover passwords and edit students with known values,
then scan every stored entry for those values and for password hashes.

### Who can read it

Only administrators (`Permission.ViewAuditLog`). The Audit Log page is not created for
instructors, and the service refuses them too; such attempts are themselves recorded.

### Protection inside the application

- **Append only.** The repository interface has no update or delete method, and no SQL in the
  application changes or deletes entries (checked by a test that scans the source code).
- **Database triggers** reject every `UPDATE` and `DELETE` on the `AuditLog` table. Inserts are
  checked too: a new entry must have a higher ID than the last one, a new hash, and must point
  to the last entry's hash. This also blocks `INSERT OR REPLACE`, which would otherwise delete
  the replaced row without firing the DELETE trigger. The triggers can not compute SHA-256, so a
  forged entry appended by hand is only found by the integrity check.
- **No foreign keys**: entries stay when the user, student or course they mention is deleted.
- **Hash chain.** Each entry stores the SHA-256 hash of its own fields and of the previous
  entry's hash. *Verify integrity* on the Audit Log page recomputes the chain and reports the
  first entry that was changed, inserted or removed outside the application.

### Limitations: direct access to the SQLite file

The audit log is protected against changes **through the application**. It can not be fully
protected against someone who can write to the database file itself, because the file is an
ordinary file on the local disk:

1. **Triggers can be removed.** Anyone who opens the file with an SQLite tool can drop the
   triggers and then change or delete entries.
2. **The hash chain detects, it does not prevent.** It reveals changes to or removal of entries
   in the middle of the log. But the hashes are not secret (there is no key), so a determined
   attacker can recompute the chain after editing it, or **cut off the newest entries**. Neither
   leaves a trace that the application could detect on its own.
3. **The whole file can be replaced** with an older copy or a backup, or deleted. Restoring a
   backup in the application does the same, but is recorded (see [Backup and restore](#backup-and-restore)).
4. **Encryption does not help on the computer itself.** The key is kept on the same computer
   (see [Database encryption](#database-encryption)), so anyone who can run programs there can
   open the database, change it and recompute the hash chain.
5. **The clock is the computer's clock.** Times are only as trustworthy as the system time.
6. **The application has no protection against an administrator of the computer.** Windows
   administrators can read, copy and replace any file.

Recommended measures for real use:

- Keep the database in a folder that only the people allowed to use the program can write to
  (NTFS permissions), and do not share it over the network.
- Make regular backups to a place the users can not change (for example a backup server or
  write-once storage), and keep several generations. A backup's log can later be compared with
  the live log; differences in shared entries reveal editing.
- Run *Verify integrity* regularly, and after any suspicion.
- For stronger guarantees, entries would have to leave the computer as they are written (to a
  central log server or a write-once store), or the chain head would have to be signed with a
  key the users do not have. Both are beyond the scope of this local application.

## Exported reports

An exported report is an ordinary file outside the encrypted database: whoever has the file can
read the names and attendance in it. Store and share it like any other personal data, and delete
it when it is no longer needed.

- Files are written next to the chosen name first and then moved into place, so a failed export
  never leaves half a report or damages an existing file.
- **CSV formula injection:** text that starts with `=`, `+`, `-`, `@`, a tab or a carriage return
  gets a leading apostrophe, so a spreadsheet shows it instead of running it as a formula. Excel
  files store such text as text, never as a formula.
- The Excel and PDF files name the application as their author, not the Windows user.

## Reporting a problem

Please report security problems **privately**, not in a public issue: use *Report a vulnerability*
on the **Security** tab of the repository (GitHub private vulnerability reporting). Describe the
problem and how to reproduce it; do not include real personal data. Other bugs can be reported
as normal issues.
