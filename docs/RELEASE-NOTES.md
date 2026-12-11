# Student Attendance Management System 1.0.0

First public release. The application started as a university capstone project and was
rebuilt into a layered, tested Windows application with accounts, an encrypted database,
reports and an English, Turkish and Dutch interface.

## Download and run

1. Install the **.NET 10 Desktop Runtime (x64)** from Microsoft if it is not installed yet
   (Windows asks for it on the first start otherwise).
2. Extract `StudentAttendanceSystem-1.0.0-win-x64.zip` to a folder you can write to,
   for example `Documents\StudentAttendanceSystem`.
3. Start `StudentAttendanceSystem.exe`.
4. Create the first administrator account (leave *Add fictional demo data* ticked to try the
   application). Keep the **recovery code** it shows: it resets the password if it is
   forgotten.
5. After signing in, the **database recovery key** is shown. Store it away from the computer:
   it is the only way to open the database on another computer or after Windows is reinstalled.

On the first start the application creates `Data\attendance.db` next to the program. The setup
window offers **fictional demo data** (10 students, 4 courses), ticked by default; untick it to
start with your own data only. The theme and language are saved in
`Data\preferences.json`, backups in `Data\Backups`. To start over, close the program and
delete the `Data` folder.

The build is not code-signed, so Windows SmartScreen may show a warning: choose
*More info → Run anyway* if you trust the source.

If the folder can not be written to (for example a folder under `Program Files`), the program
says so at start-up and closes: move the folder somewhere you can write to and start it again.

## Updating to a later version

Extract the new version to a new folder and copy the whole `Data` folder of the old one into it,
**including `attendance.db.key`**: without the key file the database opens only with the
recovery key. Make a backup first (*Backup* page) to be safe. Older databases are upgraded
automatically at the first start, after a backup copy.

## Highlights

- **Attendance:** students, courses, enrollments, taking attendance (mouse or `P` / `A` / `E`
  keys) and attendance history with search and filters
- **Absence rule:** 3 absences allowed per course; students at risk and failed students are
  highlighted; excused absences do not count
- **Notifications:** an SMS to the student after each new absence and an alert to the instructor
  when 3 or more students miss a lesson, sent through an outbox with automatic retries
  *(simulated, see below)*
- **Dashboard** with figures from the database and weekly attendance and absence charts
- **Reports:** student and course summaries and attendance records for any period, exported to
  Excel, PDF or CSV
- **Accounts and roles:** administrators and instructors; instructors see only their own
  courses; passwords hashed with PBKDF2, accounts locked after five wrong attempts
- **Encrypted database** with a recovery key, **backup and restore** with a daily automatic backup
- **Audit log** of sign-ins, changes and exports, hash-chained so changes to it are detected
- **English, Turkish and Dutch**: chosen on the sign-in window or from the menu, without signing out
- Light and dark theme, high-DPI aware layout, keyboard shortcuts
- Databases of the original application are upgraded automatically, with a backup first
- **Tested at scale** with 5,000 students and 500,000 attendance records: the dashboard opens in
  about a second, reports are exported in a few seconds

## Important

- **SMS sending is simulated.** No SMS or other message leaves the computer; the texts are
  shown in the application and kept in its outbox only.
- **Protect the recovery key and the backups.** Anyone with the recovery key and a copy of the
  database or a backup can read it.
- The database is local to this computer; there is no network or multi-user access.
- CSV files are comma-separated. To open a report in Excel with Turkish or Dutch regional
  settings, export it in the Excel format (a CSV opened by double-click shows in one column).

The full list of limitations is in the *Known limitations* section of `README.md`, and the
security model in `docs/SECURITY.md` of the source repository.

## License

The application is licensed under the MIT License (`LICENSE` in the package). The third-party
components it includes keep their own licenses, listed in `THIRD-PARTY-NOTICES.txt`.

## Checksums

`SHA256SUMS.txt` contains the SHA-256 hash of the zip file.
