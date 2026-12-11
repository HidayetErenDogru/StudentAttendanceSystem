# Security

This document describes the application's security mechanisms and, just as importantly, what
they do **not** protect against. The application is a local, single-computer desktop program
with an SQLite database file; every statement below should be read with that in mind.

## Accounts and sign-in

- Passwords and recovery codes are stored only as salted PBKDF2-SHA256 hashes. No password is
  written in the source code; the first administrator is created on first start.
- Five failed attempts lock an account for 15 minutes. Unknown user names take as long to reject
  as wrong passwords, and inactive accounts get the same message, so neither can be probed.

## Roles and permissions

- **Administrator**: everything. **Instructor**: the dashboard, students and attendance of the
  courses assigned to them, read only except for taking attendance.
- Permissions are enforced in the service layer, not only by hiding menu items. Every check
  reads the account from the database again, so deactivating or demoting a user takes effect at
  their next action.
- The last active administrator can not be demoted, deactivated or deleted (service rule and
  database trigger).

## Audit log

### What is recorded

| Area | Actions |
|---|---|
| Sign-in | successful and failed sign-ins (wrong password, unknown user, inactive or locked account), lockouts, sign-out |
| Passwords | first administrator setup, password change, recovery with the recovery code, reset by an administrator |
| Data | students, courses: created, updated (names of the changed fields), deleted; enrollments: students added and removed |
| Attendance | records created (counts per status) and statuses changed (student ID, old and new status) |
| Users | created, updated, role changed, activated, deactivated, password reset, deleted, courses assigned |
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
3. **The whole file can be replaced** with an older copy or a backup, or deleted.
4. **The file is not encrypted** (planned for Phase 8.4). Anyone who can read it can read the
   log and every other table.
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

## Reporting a problem

This is a portfolio project. Please open an issue in the repository for any security problem
you find; do not include real personal data.
