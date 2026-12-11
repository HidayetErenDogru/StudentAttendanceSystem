<p align="center">
  <img src="docs/images/logo.png" alt="Student Attendance Management System logo" width="96" height="96">
</p>

<h1 align="center">Student Attendance Management System</h1>

<p align="center">
  A Windows desktop application for recording course attendance, enforcing an absence limit
  and notifying students and instructors – built with C#, .NET 10, WinForms and SQLite.
</p>

<p align="center">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10.0-512BD4">
  <img alt="WinForms" src="https://img.shields.io/badge/UI-WinForms-0078D4">
  <img alt="SQLite" src="https://img.shields.io/badge/database-SQLite-003B57">
  <img alt="Tests" src="https://img.shields.io/badge/tests-744%20passing-2EA44F">
  <img alt="Line coverage" src="https://img.shields.io/badge/line%20coverage-88%25-2EA44F">
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-lightgrey">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-blue"></a>
</p>

<p align="center">
  <img src="docs/screenshots/light-1-dashboard.png" alt="Dashboard in the light theme" width="900">
</p>

> [!IMPORTANT]
> **SMS sending is simulated.** The application never sends real SMS or any other message.
> Notification texts are shown in the application and kept in a local outbox only.

---

## Contents

- [About the project](#about-the-project)
- [Features](#features)
- [Screenshots](#screenshots)
- [Technology](#technology)
- [Architecture](#architecture)
- [Database](#database)
- [Getting started](#getting-started)
- [Using the application](#using-the-application)
- [Testing](#testing)
- [Continuous integration and releases](#continuous-integration-and-releases)
- [Project structure](#project-structure)
- [Known limitations](#known-limitations)
- [Privacy](#privacy)
- [License](#license)

## About the project

The application started as a university capstone project: a small WinForms program that
records which students attended a lesson and warns students who are close to failing a
course because of absences. It was then rebuilt step by step into a maintainable,
tested application while keeping its original purpose, business rules and database:

- a layered architecture (Forms → Services → Repositories → Data) with dependency injection
  through constructors, enforced by architecture tests;
- a versioned database schema with automatic, backed-up upgrades of existing databases;
- user accounts with roles, an encrypted database, backups and a tamper-evident audit log;
- 744 automated tests running against temporary databases, including UI tests of the real window;
- a modern single-window interface in English, Turkish and Dutch, with a dashboard, light and
  dark themes and high-DPI support;
- continuous integration with GitHub Actions and a packaged Windows release.

## Features

**Dashboard**
- Totals computed from the database: students, courses, attendance rate, absences,
  students at risk, failed students, simulated SMS messages and instructor alerts
- Weekly attendance-rate chart and weekly absence chart (last 8 weeks, hover for details)
- Per-course attendance bars, students needing attention and the most recent lessons

**Students and courses**
- Add, edit and delete with inline validation (required fields, unique student number)
- Search by number, name, department, phone or code (case- and accent-insensitive, Turkish letters included) and
  filter by department or instructor
- Deleting asks for confirmation and states how many attendance records are affected

**Enrollments**
- Choose which students take each course; only enrolled students appear on its attendance sheet
- Enroll or remove all shown students at once, with an unsaved-changes guard

**Taking attendance**
- Pick a course and a date; every student starts as *Present*
- Mark *Absent* / *Excused* with buttons, by clicking the status, or with the keyboard (`P`, `A`, `E`, `Space`)
- Saving shows **one summary window** with every notification of the lesson
  (instead of one message box per student)

**Absence rule and notifications**
- A student may miss **3** lessons per course; the 4th absence means failing the course.
  Excused absences do not count.
- After each new absence the student receives an SMS with the number of absences left,
  a final warning, or a failure notice *(simulated)*
- When **3 or more** students miss the same lesson, the instructor receives an alert *(simulated)*
- A notification is created at most once per student (SMS) and once per lesson (instructor alert),
  even if a status is changed back and forth

**Notification outbox** *(administrators)*
- Every SMS and alert is written to an outbox first, then sent; nothing is lost when sending fails
- Temporary failures are retried after 1, 5, 15 and 60 minutes (5 attempts); permanent ones
  (e.g. a rejected phone number) fail at once
- The *Notifications* page lists every message with its status, attempts and last error;
  *Send now*, *Retry selected* and *Cancel selected*; waiting messages are sent every minute

**Attendance history**
- Every saved lesson of a course, filterable by date range, status and student

**Reports**
- Student attendance summary, course attendance summary and attendance records for any period,
  for one course or all courses (instructors: their own courses)
- Shown on screen first, then exported as an **Excel** workbook (typed numbers, percentages and
  dates, filters), a **PDF** document (landscape A4, header on every page) or a **CSV** file
- Exports are audited; CSV text that spreadsheets would run as a formula is neutralised

**Accounts and roles**
- No built-in password: the first administrator is created on the first start
- *Administrators* manage everything; *instructors* see and take attendance only for the courses
  assigned to them. Permissions are checked in the service layer, not only by hiding menu items
- Passwords are stored as salted PBKDF2 hashes; five wrong attempts lock an account for
  15 minutes; new users get a temporary password that must be changed at the first sign-in;
  a one-time recovery code resets a forgotten password; users change their own password from
  the menu; the session locks after 15 minutes without input and asks for the password
  again

**Audit log** *(administrators)*
- Sign-ins, changes, exports, backups and refused actions are recorded with user, time and outcome
- The entries are hash-chained, so a changed or deleted entry is detected (*Verify integrity*)
- Filter by date, user, action and outcome

**Encrypted database**
- The database file is encrypted; its key is protected by Windows for this computer
- Administrators keep a recovery key that opens the database on another computer

**Backup and restore** *(administrators)*
- *Back up now* or to a chosen file; an automatic backup once a day, at start-up or while the
  application is open (newest 10 kept)
- Every backup is encrypted and checked after writing; the list shows what each one holds
- Restoring checks the file, backs up the current database first and replaces it in one step;
  backups of another installation need its recovery key

**Interface**
- Left navigation menu, `Ctrl+1` … `Ctrl+9` and `Ctrl+0` to switch pages (the pages of the user's role; the first ten items)
- **English, Turkish and Dutch**: the language follows the Windows language on first start and can be changed on
  the sign-in window or with the globe button in the menu (the user stays signed in); dates,
  numbers and percentages follow the chosen language, and reports are exported in it
- Light and dark theme (follows Windows on first start, then remembered)
- Per-monitor high-DPI support and layouts that adapt to the window size
- Friendly error, success and confirmation messages; *Cancel* is the default for destructive actions

## Screenshots

| Light theme | Dark theme |
|---|---|
| ![Dashboard, light](docs/screenshots/light-1-dashboard.png) | ![Dashboard, dark](docs/screenshots/dark-1-dashboard.png) |
| ![Take attendance, light](docs/screenshots/light-5-attendance.png) | ![Take attendance, dark](docs/screenshots/dark-5-attendance.png) |
| ![Reports, light](docs/screenshots/light-11-reports.png) | ![Reports, dark](docs/screenshots/dark-11-reports.png) |
| ![Notifications, light](docs/screenshots/light-10-notifications.png) | ![Notifications, dark](docs/screenshots/dark-10-notifications.png) |
| ![Sign-in window, light](docs/screenshots/login-light.png) | ![Sign-in window, dark](docs/screenshots/login-dark.png) |

<details>
<summary>All pages</summary>

| Light theme | Dark theme |
|---|---|
| ![Students, light](docs/screenshots/light-2-students.png) | ![Students, dark](docs/screenshots/dark-2-students.png) |
| ![Courses, light](docs/screenshots/light-3-courses.png) | ![Courses, dark](docs/screenshots/dark-3-courses.png) |
| ![Enrollments, light](docs/screenshots/light-4-enrollments.png) | ![Enrollments, dark](docs/screenshots/dark-4-enrollments.png) |
| ![Attendance history, light](docs/screenshots/light-6-history.png) | ![Attendance history, dark](docs/screenshots/dark-6-history.png) |
| ![Users, light](docs/screenshots/light-7-users.png) | ![Users, dark](docs/screenshots/dark-7-users.png) |
| ![Audit log, light](docs/screenshots/light-8-auditlog.png) | ![Audit log, dark](docs/screenshots/dark-8-auditlog.png) |
| ![Backup, light](docs/screenshots/light-9-backup.png) | ![Backup, dark](docs/screenshots/dark-9-backup.png) |

</details>

<details>
<summary>Turkish and Dutch</summary>

| | |
|---|---|
| ![Dashboard in Turkish](docs/screenshots/tr-dashboard.png) | ![Take attendance in Turkish](docs/screenshots/tr-attendance.png) |
| ![Reports in Dutch](docs/screenshots/nl-reports.png) | ![Sign-in window in Dutch](docs/screenshots/nl-login.png) |

</details>

<details>
<summary>Instructor view, dialogs and exported PDF</summary>

| | |
|---|---|
| ![Instructor dashboard: only their courses and a shorter menu](docs/screenshots/instructor-dashboard.png) | ![Instructor taking attendance](docs/screenshots/instructor-attendance.png) |
| ![Notification summary after saving](docs/screenshots/light-summary.png) | ![Notification summary, dark](docs/screenshots/dark-summary.png) |
| ![Delete confirmation](docs/screenshots/dark-confirm.png) | ![Inline validation](docs/screenshots/light-validation.png) |
| ![Database recovery key](docs/screenshots/light-recovery-key.png) | ![Student attendance summary exported as PDF](docs/screenshots/report-pdf.png) |

</details>

<details>
<summary>Minimum window size</summary>

| | |
|---|---|
| ![Dashboard at the minimum window size](docs/screenshots/small-dashboard.png) | ![Take attendance at the minimum window size](docs/screenshots/small-attendance.png) |
| ![Students at the minimum window size](docs/screenshots/small-students.png) | ![Reports at the minimum window size](docs/screenshots/small-reports.png) |

</details>

All screenshots were taken from the real application at 150 % display scaling with a
temporary database containing the fictional demo data. The recovery key shown belongs to that
temporary database.

## Technology

| Area | Choice |
|---|---|
| Language / runtime | C# 14, .NET 10 (LTS), nullable reference types enabled |
| User interface | Windows Forms with custom themed controls (no third-party UI library) |
| Database | SQLite through `Microsoft.Data.Sqlite.Core` 11.0, with the SQLite3 Multiple Ciphers native library (`SQLite3MC.PCLRaw.bundle` 2.8) for encryption |
| Key protection | Windows DPAPI (`System.Security.Cryptography.ProtectedData`, part of the Windows Desktop runtime) |
| Reports | `ClosedXML` 0.105 (Excel, MIT) and `PDFsharp-MigraDoc` 6.2.4 (PDF, MIT – pinned: PDFsharp 6.5 and later are AGPL-3.0) |
| Charts, icons, logo | Drawn with GDI+ and the Windows icon font – no chart package |
| Tests | xUnit 2.9, Microsoft.NET.Test.Sdk, built-in Microsoft code coverage |
| CI / CD | GitHub Actions on `windows-latest` |

The application uses four runtime NuGet packages: `Microsoft.Data.Sqlite.Core`,
`SQLite3MC.PCLRaw.bundle`, `ClosedXML` and `PDFsharp-MigraDoc`. With their dependencies they
are MIT licensed, except `SQLitePCLRaw.core` and `SixLabors.Fonts` 1.0 (used by ClosedXML to
measure column widths), which are Apache-2.0. `PdfSharp.WPFonts.dll`, which comes with PDFsharp and
holds Microsoft's Segoe WP fonts without a stated license, is left out of the build: the PDF
reports use the fonts of Windows.

## Architecture

```mermaid
flowchart TB
    Forms["Forms<br/>pages, themed controls, dialogs"] --> Services["Services<br/>use cases, business rules"]
    Services --> Repositories["Repository interfaces"]
    Impl["SQLite / JSON repositories"] -. implement .-> Repositories
    Impl --> Data["Data<br/>schema, migrations"] --> DB[("SQLite")]
    Services -. INotificationSender .-> Sim["Simulated SMS sender"]
```

- **Forms** contain no SQL and no business rules; **Services** contain the rules and depend
  only on repository interfaces; **Repositories** contain all SQL. The dependency direction
  is checked by automated architecture tests.
- `Program.CreateMainForm` is the single composition root; the UI tests start the
  application through it with a temporary database.
- Saving a lesson is one transaction that also queues its notifications, planned from the saved
  changes: records and notifications are stored together or not at all.
- Texts are translated with `L.T("English text")` from embedded JSON catalogs. Only what is shown
  is translated: stored values (statuses, audit entries) stay English, so a database works in
  every language.

See **[docs/architecture.md](docs/architecture.md)** for the detailed layer diagram, the
attendance-saving sequence diagram, schema versions and business rules.

## Database

```mermaid
erDiagram
    Students ||--o{ Enrollments : "is enrolled in"
    Courses  ||--o{ Enrollments : "has"
    Students ||--o{ Attendance : "has"
    Courses  ||--o{ Attendance : "records"
    Courses  ||--o{ Notifications : "for lesson of"
    Students |o--o{ Notifications : "receives SMS"
    Courses  ||--o{ Outbox : "for lesson of"
    Students |o--o{ Outbox : "SMS to"
    Users    |o--o{ Courses : "teaches"

    Students {
        INTEGER StudentID PK
        TEXT StudentNumber UK
        TEXT FullName
        TEXT Department
        TEXT ClassLevel
        TEXT PhoneNumber
    }
    Courses {
        INTEGER CourseID PK
        TEXT CourseCode
        TEXT CourseName
        TEXT InstructorName
        INTEGER InstructorUserID FK
    }
    Enrollments {
        INTEGER CourseID PK, FK
        INTEGER StudentID PK, FK
    }
    Attendance {
        INTEGER AttendanceID PK
        INTEGER StudentID FK
        INTEGER CourseID FK
        TEXT AttendanceDate
        TEXT Status
        TEXT Notes
    }
    Notifications {
        INTEGER NotificationID PK
        TEXT Kind
        INTEGER CourseID FK
        TEXT AttendanceDate
        INTEGER StudentID FK
        TEXT SentAt
    }
    Outbox {
        INTEGER OutboxID PK
        TEXT Kind
        INTEGER CourseID FK
        TEXT AttendanceDate
        INTEGER StudentID FK
        TEXT Body
        TEXT Status
        INTEGER Attempts
        TEXT NextAttemptAt
        TEXT LastError
    }
    Users {
        INTEGER UserID PK
        TEXT UserName UK
        TEXT DisplayName
        TEXT PasswordHash
        TEXT Role
        INTEGER IsActive
        INTEGER MustChangePassword
    }
    AuditLog {
        INTEGER AuditID PK
        TEXT OccurredAt
        TEXT UserName
        TEXT Action
        TEXT Outcome
        TEXT Details
        TEXT PreviousHash
        TEXT Hash
    }
```

- One status per student, course and day: `UNIQUE(StudentID, CourseID, AttendanceDate)`; the status
  must be `Present`, `Absent` or `Excused` (checked by the service and by triggers).
- Foreign keys are enforced; deletes remove dependent rows in one transaction.
- `Notifications` makes each notification unique per lesson; `Outbox` holds its text, phone
  number and delivery state (`Pending`, `Sending`, `Sent`, `Failed`, `Cancelled`). Sent and
  cancelled messages are deleted after 180 days.
- `Users` holds accounts (PBKDF2 password hashes, never passwords); a trigger keeps at least one
  active administrator. `AuditLog` is append-only: each entry stores the hash of the one before it.
- The schema version is kept in `PRAGMA user_version`. Older databases are upgraded
  automatically at start-up, **after a backup copy** (`attendance.db.v{n}-{timestamp}.bak`)
  is written next to the database.
- The file is **encrypted** (ChaCha20-Poly1305). Its key is kept in `attendance.db.key`,
  protected by Windows DPAPI for this computer; administrators keep a recovery key that opens
  the database on another computer. A database from an earlier version is encrypted at the
  first start. Details and limits: [docs/SECURITY.md](docs/SECURITY.md#database-encryption).

## Getting started

### Run the release build

1. Install the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Download `StudentAttendanceSystem-<version>-win-x64.zip` from the *Releases* page and
   extract it to a folder you can write to.
3. Start `StudentAttendanceSystem.exe`.
4. On the first start, create the first administrator account and keep the one-time recovery
   code it shows. Leave *Add fictional demo data* ticked to try the application, or untick it
   to start with your own data. After signing in, the database recovery key is shown: store it away from the
   computer (see *Using the application*).

The build is not code-signed, so Windows SmartScreen may ask for confirmation.

If the folder can not be written to (for example a folder under `Program Files`), the program
says so at start-up and closes: move the folder somewhere you can write to and start it again.

### Update to a new version

1. Close the program. To be safe, make a backup first (*Backup* page, *Back up now*).
2. Extract the new version to a new folder.
3. Copy the whole `Data` folder from the old folder into the new one, **including
   `attendance.db.key`**. Without the key file the database opens only with the recovery key.
4. Start the new version. A database from an older version is upgraded automatically, after a
   backup copy is written next to it.

### Build from source

Requirements: Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
(Visual Studio 2026 or later works as well – open `StudentAttendanceSystem.sln`).

```powershell
git clone <repository-url>
cd StudentAttendanceSystem
dotnet build StudentAttendanceSystem.sln --configuration Release
dotnet run --project src/StudentAttendanceSystem --configuration Release
```

Create the same package as the release workflow:

```powershell
dotnet publish src/StudentAttendanceSystem/StudentAttendanceSystem.csproj `
  --configuration Release --runtime win-x64 --self-contained false `
  -p:DebugType=None -p:ContinuousIntegrationBuild=true `
  --output publish/StudentAttendanceSystem
```

## Using the application

- **Data location:** the database is created as `Data\attendance.db` next to the program, with
  its key file `Data\attendance.db.key` and the theme and language choice `Data\preferences.json`. Close the
  program and delete the `Data` folder to start again with the setup window.
- **Backups:** `Data\Backups`, see the *Backup* page. Copy them to another drive regularly.
- **Recovery key:** after the first sign-in, an administrator is shown the database recovery
  key. Store it away from the computer: it is the only way to open the database on another
  computer or after Windows is reinstalled. It can be shown again on the *Backup* page.
- **Demo data:** the setup window offers 10 students and 4 courses to try the application
  (ticked by default; untick it to start with your own data only). It is added only to an
  empty database, once. All names and phone numbers are fictional (phone numbers use the
  `0555 000 00xx` range).
- **Keyboard:** `Ctrl+1` … `Ctrl+9`, `Ctrl+0` pages · on *Take Attendance* `P` / `A` / `E` mark the
  selected students, `Space` cycles the status · `Esc` closes dialogs.

## Testing

```powershell
dotnet test StudentAttendanceSystem.sln
```

Every test creates its own temporary SQLite database in `%TEMP%\StudentAttendanceSystem.Tests`
and deletes it afterwards; the real database is never used. UI tests open the real main
window off-screen and answer dialogs with a test double.

With code coverage (Cobertura XML in `TestResults`):

```powershell
dotnet test StudentAttendanceSystem.sln --collect "Code Coverage;Format=cobertura" --results-directory TestResults
```

### Results (version 1.0.0)

| | Result |
|---|---|
| Tests | **744 passed**, 0 failed, 0 skipped |
| Build | 0 errors, 0 warnings (`-warnaserror` in CI) |
| Line coverage | **88.3 %** of the application (Debug build) |
| Branch coverage | **75.7 %** (Debug build) |

Line / branch coverage per layer (Debug build):

| Layer | Lines | Branches |
|---|---|---|
| Models | 100 % | 85.7 % |
| Repositories | 99.2 % | 92.6 % |
| Services | 97.5 % | 87.4 % |
| Data | 97.4 % | 86.6 % |
| Localization | 97.1 % | 86.0 % |
| Reports | 96.5 % | 95.6 % |
| Forms (UI) | 82.0 % | 66.1 % |
| `Program.cs` (start-up, error windows) | 37.3 % | – |

What the tests cover:

| Area | Test files |
|---|---|
| Architecture rules (layer dependencies, no SQL in forms) | `ArchitectureTests` |
| Repositories and SQL constraints | `StudentRepositoryTests`, `CourseRepositoryTests`, `AttendanceRepositoryTests`, `AttendanceUpsertTests`, `EnrollmentTests`, `HistoryTests`, `ForeignKeyAndDeleteTests` |
| Schema, migrations, legacy databases | `DatabaseTests`, `DatabaseIntegrityTests`, `SchemaMigratorTests`, `OrphanCleanupMigrationTests`, `CompatibilityTests`, `DbDateTests` |
| Accounts, roles and permissions | `AuthServiceTests`, `PasswordHasherTests`, `UserServiceTests`, `AuthorizationTests`, `AccountFormTests`, `RoleUiTests`, `SecurityTests`, `SessionLockTests` |
| Audit log | `AuditLogTests`, `AuditLogPageTests` |
| Encryption, recovery key, backup and restore | `DatabaseEncryptionTests`, `DatabaseSecurityTests`, `BackupTests`, `SecretClipboardTests` |
| Business rules, notifications and the outbox | `AttendanceServiceTests`, `AttendanceScenarioTests`, `NotificationTests`, `OutboxTests`, `ValidationTests`, `StudentServiceTests`, `StudentCourseScenarioTests`, `DashboardServiceTests` |
| Reports (Excel, PDF, CSV) | `ReportTests` |
| Languages (catalogs, formats, every page in Turkish and Dutch, switching) | `LocalizationTests` |
| Start-up, data folder and demo data | `DataFolderTests`, `DemoDataTests` |
| Volume: 5,000 students and 500,000 attendance records (dashboard, lists, saving, reports, backup) | `VolumeTests` |
| Workflows (pinned actions, release version check), package vulnerability check, Dependabot | `DependencySecurityTests`, `WorkflowTests` |
| MIT license, licenses and notices of every shipped library, release package contents | `LicenseTests` |
| Regressions of fixed defects | `RegressionTests` |
| User interface (real window, layout at minimum size, themes, texts, tables) | `FormSmokeTests` |

## Continuous integration and releases

- **[Build and test](.github/workflows/ci.yml)** runs on every push to `main`, every pull
  request, once a week and on demand: restore, a check of all NuGet packages (direct and
  transitive) for known vulnerabilities, Release build with warnings as errors, all tests with
  coverage, a test and coverage summary on the run page, and the Windows build as a
  downloadable artifact.
- **[Release](.github/workflows/release.yml)** runs when a tag such as `v1.0.0` is pushed:
  it checks that the tag matches `<Version>` in the project file, checks the packages for
  vulnerabilities, builds and tests, packages
  `StudentAttendanceSystem-<version>-win-x64.zip` with a SHA-256 checksum and creates a
  **draft** GitHub release for review.
- **[Dependabot](.github/dependabot.yml)** proposes updates of NuGet packages and GitHub Actions
  weekly, as pull requests that go through the same checks. It never proposes PDFsharp 6.5 or
  later, which is licensed under the AGPL.
- Every action is pinned to a full commit hash (with its version in a comment, which Dependabot
  keeps up to date), and the release tag reaches the scripts as an environment variable.
  `global.json` states the minimum SDK (10.0.100); CI builds with the latest .NET 10 SDK.

## Project structure

```
StudentAttendanceSystem.sln
src/StudentAttendanceSystem/
├── Program.cs            entry point and composition root
├── Forms/                main window, pages, themed controls, charts, dialogs, logo
├── Services/             use cases and business rules
├── Reports/              Excel, PDF and CSV report writers
├── Localization/         L (translation, formats) and the Turkish and Dutch catalogs
├── Repositories/         repository interfaces and SQLite / JSON implementations
├── Models/               plain data records
├── Data/                 connection, schema, migrations, demo data
└── Resources/app.ico     application icon
tests/StudentAttendanceSystem.Tests/   xUnit tests (temporary databases, UI tests)
docs/                     architecture, release notes, screenshots, logo
.github/workflows/        CI and release pipelines
LICENSE                   MIT License
THIRD-PARTY-NOTICES.txt   licenses of the included libraries
global.json               minimum .NET SDK
```

## Known limitations

- **SMS and instructor alerts are simulated.** There is no SMS gateway; integrating one
  would mean implementing `INotificationSender`. A real gateway should throw
  `NotificationDeliveryException` with `permanent: true` for errors that retrying cannot fix.
- **Notifications are sent at least once, not exactly once.** If the program stops between
  sending a message and marking it as sent, the message is sent again after 2 minutes.
- **Long actions keep the window busy.** Saving, backups, restores and report exports run on
  the window's thread with the wait cursor; for 5,000 students and 500,000 attendance records
  each takes at most about six seconds ([measured](docs/architecture.md#threads-and-volume)). Waiting
  notifications are sent in the background. A real SMS gateway would make saving wait for that
  lesson's messages.
- **Local database.** The SQLite file lives next to the program; there is no network or
  multi-user access. Sign-in, roles and the audit log protect the data inside the application,
  but not against someone who can edit the database file directly: see
  [docs/SECURITY.md](docs/SECURITY.md#limitations-direct-access-to-the-sqlite-file).
- **Encryption protects copies, not this computer.** The key is protected for the computer
  (DPAPI, every Windows account), so a copy taken elsewhere is unreadable, but programs on the
  computer itself can open the database. The recovery key can not be changed in the application.
- **Windows only.** WinForms runs on Windows 10 / 11; the release needs the .NET 10 Desktop
  Runtime (a self-contained package is possible but not provided).
- **Three languages, translated by hand.** English, Turkish and Dutch; a text that is not in a
  catalog is shown in English. Technical error details (shown under *Details*) stay English. An SMS
  or alert is written in the language in use when the attendance is saved, and is not translated
  later. Dates in tables, reports and file names stay `yyyy-MM-dd`, and CSV files keep one
  format in every language (`83.3%`), so they can be read by other programs.
- **CSV files are comma-separated** in every language. Excel with Turkish or Dutch regional
  settings expects semicolons and shows a CSV opened by double-click in one column: use the
  **Excel** format for Excel, or import the CSV with *Data → From Text/CSV*.
- **Date pickers in the dark theme** keep the light Windows style, because the native
  control cannot be recoloured.
- **The release is not code-signed**, so SmartScreen may warn on first start.
- High-DPI layout was verified at 150 % scaling (automated layout tests and a visual test of
  every page); CI runs the automated tests at 100 %. Other scaling factors were not checked by hand.

## Privacy

- All data stays on the local computer; the application makes no network connections.
- The repository contains **no real personal data**: demo students, instructors and phone
  numbers are fictional, and database files (`*.db`, backups) are excluded by `.gitignore`.
- Release binaries are built without debug symbols and with normalized source paths.

## License

Licensed under the [MIT License](LICENSE).

The third-party libraries the application uses keep their own licenses (MIT and Apache-2.0,
both compatible with the MIT License); their notices are in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Both files are part of the release package.
