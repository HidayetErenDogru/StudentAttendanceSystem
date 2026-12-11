# Student Attendance Management System 1.0.0

First public release of the modernized application.

## Download and run

1. Install the **.NET 10 Desktop Runtime (x64)** from Microsoft if it is not installed yet
   (Windows asks for it on the first start otherwise).
2. Extract `StudentAttendanceSystem-1.0.0-win-x64.zip` to a folder you can write to,
   for example `Documents\StudentAttendanceSystem`.
3. Start `StudentAttendanceSystem.exe`.

On the first start the application creates `Data\attendance.db` next to the program with
**fictional demo data** (10 students, 4 courses). The theme choice is saved in
`Data\preferences.json`. To start over, close the program and delete the `Data` folder.

The build is not code-signed, so Windows SmartScreen may show a warning: choose
*More info → Run anyway* if you trust the source.

## Highlights

- Dashboard with figures computed from the database and weekly attendance / absence charts
- Students, courses, enrollments, taking attendance and attendance history with search and filters
- Absence rule: 3 absences allowed per course; students at risk and failed students are highlighted
- One summary window for all notifications of a lesson
- Light and dark theme, high-DPI aware layout, keyboard shortcuts
- Existing databases are upgraded automatically, with a backup first

## Important

**SMS sending is simulated.** No SMS or other message leaves the computer; the texts are
shown in the application and recorded in the notification log only.

## Checksums

`SHA256SUMS.txt` contains the SHA-256 hash of the zip file.
