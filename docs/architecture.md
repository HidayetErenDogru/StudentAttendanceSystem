# Architecture

The application is a single Windows desktop program (WinForms, .NET 10) with an embedded
SQLite database. The code is split into four layers with one-way dependencies; the rules
are enforced by automated tests (`tests/StudentAttendanceSystem.Tests/ArchitectureTests.cs`).

## Layers

```mermaid
flowchart TB
    subgraph UI["Forms (presentation)"]
        MainForm["MainForm<br/>navigation, theme switch"]
        Pages["Pages<br/>Dashboard · Students · Courses · Enrollments<br/>Take Attendance · History · Reports<br/>Users · Notifications · Audit Log · Backup"]
        Controls["Themed controls<br/>AppGrid · WeeklyChart · StatCard · dialogs"]
        Sender["SimulatedNotificationSender<br/>(no real SMS)"]
    end

    subgraph Services["Services (business rules)"]
        StudentService
        CourseService
        EnrollmentService
        AttendanceService
        DashboardService
        ReportService
        Account["AuthService · UserService<br/>Authorizer · AuditTrail"]
        Admin["AuditLogService · BackupService<br/>NotificationService · DatabaseSecurityService"]
        PreferencesService
        Policy["AbsencePolicy<br/>AbsenceNotificationPlanner<br/>InputValidator"]
    end

    subgraph Repos["Repositories (data access)"]
        Interfaces["IStudentRepository · ICourseRepository<br/>IEnrollmentRepository · IAttendanceRepository<br/>INotificationOutboxRepository · IDashboardRepository<br/>IUserRepository · IAuditLogRepository · IReportRepository<br/>IBackupRepository · IDatabaseKeyRepository · IPreferencesRepository"]
        Impl["SQLite implementations<br/>JsonPreferencesRepository"]
    end

    subgraph Data["Data"]
        Database["Database<br/>connection, schema, demo data"]
        Migrator["SchemaMigrator + Migrations<br/>versioned upgrades with backup"]
    end

    SQLite[("attendance.db<br/>SQLite")]
    Prefs[("preferences.json")]

    MainForm --> Pages --> Controls
    Pages --> Services
    Services --> Interfaces
    Services -. INotificationSender .-> Sender
    Impl -. implements .-> Interfaces
    Impl --> Database --> SQLite
    Database --> Migrator
    Impl --> Prefs
```

| Layer | Responsibility | May use |
|---|---|---|
| **Forms** | Windows, pages, themed controls, dialogs. No SQL, no business rules. | Services, Models |
| **Services** | Use cases and rules: validation, the absence limit, which notifications to send, dashboard statistics, report contents. | Repository interfaces, Models |
| **Reports** | File writers behind `IReportWriter` (Services): Excel (ClosedXML), PDF (PDFsharp-MigraDoc), CSV. They only format a finished `ReportTable`. | Services (report model), ClosedXML, PDFsharp-MigraDoc |
| **Repositories** | SQL queries behind interfaces; one class per aggregate. | Data, Models |
| **Data** | Connection string, encryption and its key (DPAPI key file, recovery key), backups and restore, schema creation, versioned migrations, demo data. | Microsoft.Data.Sqlite (SQLite3 Multiple Ciphers) |
| **Models** | Plain records shared by all layers. | – |
| **Localization** | `L`: the interface language, translation of English texts from embedded catalogs, and the date, number and percentage formats of the language. | – (usable from every layer) |

`Program.CreateMainForm` is the composition root: it creates the repositories, services and
pages and passes them in through constructors (no service locator, no static state in the
services). Tests use the same root with a temporary database and fake dialogs.

## Saving attendance

Saving one lesson is a single transaction that stores the statuses *and* queues their
notifications: if any part fails, nothing is stored. Notifications are planned inside that
transaction from the changes that were actually saved, and the `Notifications` table makes sure
every student gets at most one SMS and the instructor at most one alert per lesson, even when a
status is changed back and forth.

Each notification goes through an **outbox** (transactional outbox pattern): it is written to
`Outbox` in the same transaction as the attendance and its once-per-lesson record, and only then
sent. Sending is `NotificationDispatcher`: it claims due messages under a write lock (`BEGIN IMMEDIATE`, status
`Sending` with a 2-minute lease), sends them and marks each one `Sent`, or `Pending` with the
next attempt time (1, 5, 15, 60 minutes), or `Failed` after 5 attempts or a permanent error
(`NotificationDeliveryException` with `Permanent`). A message whose lease runs out (the program
stopped while sending) is claimed again, so delivery is *at least once*. The lesson's messages
are sent right after saving (on the window's thread, so the page can show the result); what is
due is sent at start-up and every minute on a worker thread (see [Threads](#threads-and-volume));
administrators manage the outbox on the *Notifications* page (`NotificationService`, permission
`ManageNotifications`; retry and cancel are audited).

```mermaid
sequenceDiagram
    actor Instructor
    participant Page as AttendancePage
    participant Service as AttendanceService
    participant Repo as AttendanceRepository
    participant Outbox as NotificationOutboxRepository
    participant Sender as INotificationSender (simulated)

    Instructor->>Page: Mark absent / excused, Save
    Page->>Service: Save(sheet)
    Service->>Repo: SaveAttendance(records, plan)
    Note over Repo: one transaction
    Repo->>Repo: Upsert statuses
    Repo->>Service: plan(changes, absence counts)
    Service-->>Repo: Messages (AbsenceNotificationPlanner:<br/>new absences, ≥ 3 absent → instructor alert)
    Repo->>Repo: Once-per-lesson record + outbox row per message, commit
    Repo-->>Service: Changes + outbox IDs
    Service->>Outbox: ClaimDue (this lesson's messages)
    Service->>Sender: Send SMS texts and instructor alert
    Service->>Outbox: MarkSent, or MarkAttemptFailed (retry later)
    Service-->>Page: AttendanceSaveResult (saved records, notices)
    Page-->>Instructor: One summary window for all notifications
```

## Database

```mermaid
erDiagram
    Students ||--o{ Enrollments : "is enrolled in"
    Courses  ||--o{ Enrollments : "has"
    Students ||--o{ Attendance : "has"
    Courses  ||--o{ Attendance : "records"
    Courses  ||--o{ Notifications : "for lesson of"
    Students |o--o{ Notifications : "receives SMS"

    Students {
        INTEGER StudentID PK
        TEXT StudentNumber UK "unique"
        TEXT FullName "required"
        TEXT Department
        TEXT ClassLevel
        TEXT PhoneNumber
    }
    Courses {
        INTEGER CourseID PK
        TEXT CourseCode
        TEXT CourseName "required"
        TEXT InstructorName
    }
    Enrollments {
        INTEGER CourseID PK, FK
        INTEGER StudentID PK, FK
    }
    Attendance {
        INTEGER AttendanceID PK
        INTEGER StudentID FK
        INTEGER CourseID FK
        TEXT AttendanceDate "yyyy-MM-dd"
        TEXT Status "Present / Absent / Excused"
        TEXT Notes
    }
    Notifications {
        INTEGER NotificationID PK
        TEXT Kind "StudentAbsence / InstructorAlert"
        INTEGER CourseID FK
        TEXT AttendanceDate
        INTEGER StudentID FK "only for StudentAbsence"
        TEXT SentAt
    }
```

Constraints and indexes:

- `Attendance`: `UNIQUE(StudentID, CourseID, AttendanceDate)` – one status per student per lesson;
  index `IX_Attendance_Course_Date_Status` (course, date, status, student), so that loading a lesson,
  the history and the dashboard's counts read the index alone.
- `Enrollments`: primary key `(CourseID, StudentID)`; index `IX_Enrollments_Student`.
- `Notifications`: `CHECK` that only student notifications have a student; unique index
  `UX_Notifications_Lesson` on `(Kind, CourseID, AttendanceDate, StudentID)` prevents duplicates.
- Foreign keys are enforced (`Foreign Keys=True` in the connection string). Deleting a student
  or course removes its enrollments, attendance and notification history in one transaction,
  after a confirmation that states how many attendance records are affected.

### Schema versions

The schema version is stored in SQLite's `user_version`. `SchemaMigrator` applies the missing
migrations in order, each in its own transaction, and copies the database first
(`attendance.db.v{old version}-{timestamp}.bak`, next to the database) when it holds data.

| Version | Change |
|---|---|
| 0 | Original schema: Students, Courses, Attendance |
| 1 | Removes attendance rows that point to deleted students or courses (reported, kept in the backup); index on course and date |
| 2 | `Enrollments` table – only enrolled students appear on a course's attendance sheet |
| 3 | `Notifications` log – at most one SMS per student and one alert per lesson |
| 4 | `Users` table – accounts with PBKDF2 password hashes, lockout and recovery codes |
| 5 | `Courses.InstructorUserID` – courses assigned to instructors; triggers that keep the last active administrator |
| 6 | `AuditLog` – append-only audit log (triggers refuse UPDATE and DELETE), entries chained by SHA-256 hashes; see [SECURITY.md](SECURITY.md) |
| 7 | `Outbox` – notification outbox: text, phone number, status, attempts, next attempt and last error of every SMS and instructor alert |
| 8 | Triggers that accept only `Present`, `Absent` and `Excused` as attendance status (older rows are kept and counted in the upgrade report) |
| 9 | Index on course, date, status and student in place of the one on course and date: the dashboard of a school with 500,000 attendance records opens in about a second instead of 24 |

The database file is encrypted independently of the schema version (see [SECURITY.md](SECURITY.md#database-encryption)): a file left unencrypted by an earlier version is encrypted before any migration runs, so every backup that follows is encrypted as well.

## Business rules

| Rule | Where |
|---|---|
| A student may miss **3** lessons of a course; the 4th absence fails the course. Excused absences do not count. | `AbsencePolicy` |
| After each new absence the student gets an SMS with the absences left (or a warning / failure message). | `AbsencePolicy`, `AbsenceNotificationPlanner` |
| When **3 or more** students are absent from one lesson, the instructor gets one alert. | `AbsenceNotificationPlanner` |
| Student number is unique; required fields and formats are validated before saving. | `InputValidator`, `StudentService` |
| Dashboard "at risk": 1 or 0 absences left in a course; "failed": over the limit. | `DashboardService` |

## User interface

- A sign-in window, then one main window with a left navigation menu: eleven pages for
  administrators, six for instructors; `Ctrl+1` … `Ctrl+9` and `Ctrl+0` switch to the first ten.
- Light and dark theme (`Theme`), remembered in `preferences.json` next to the database;
  the first start follows the Windows app theme. Dark title bar, scroll bars and tooltips.
- Per-monitor DPI awareness (PerMonitorV2); sizes are derived from the font, layouts use
  table/flow panels instead of fixed coordinates.
- Pages ask before leaving with unsaved changes; destructive actions ask for confirmation
  with *Cancel* as the default answer; success messages appear inline instead of pop-ups.

## Languages

The interface is available in English, Turkish and Dutch (`Localization/L.cs`).

- **The English text is the key.** Code writes `L.T("Save attendance")`, `L.F("{0} students", n)` or
  `L.Plural(n, "{0} entry", "{0} entries")`. The Turkish and Dutch catalogs (`tr.json`, `nl.json`)
  are embedded in the program and map each English text to its translation. A missing text is
  shown in English and recorded in `L.Missing`, which the layout tests check stays empty.
  A word that means different things in different places has a context:
  `L.T("Failed", "course result")` ("Kaldı") is not the "Failed" of a message ("Başarısız").
- **Only what is shown is translated.** Attendance statuses, audit actions and audit details are
  stored in English, and the grids, filters and reports translate them when they show them
  (`StatusColors.Display`, combo boxes hold a `Choice(value, text)`), so one database works in
  every language and filters compare values, not texts.
- **Formats follow the language** (`L.Culture`, `L.Date`, `L.Percent`: `%83,3` in Turkish,
  `83,3%` in Dutch). The process culture is not changed. CSV files keep one format in every
  language; ISO dates (`yyyy-MM-dd`) are used in tables and file names.
- **Choosing the language:** the first start follows the language Windows was installed in
  (English when it is neither Turkish nor Dutch); the choice is saved in `preferences.json`. The sign-in window
  has a language list, and the globe button in the menu rebuilds the main window in the new
  language on the same page without signing out (not while a page has unsaved changes).
- **Tests** (`LocalizationTests`) find every `L.T` / `L.F` / `L.Plural` text in the source and fail
  when a catalog misses one, has one that is no longer used, or drops a `{0}` placeholder; they
  open every page in Turkish and Dutch at the minimum window size and check that nothing is cut
  off and nothing is left untranslated.

## Threads and volume

- **One thread for the interface.** Saving, backups, restores and report exports run on the
  window's thread with the wait cursor, so nothing else can change the data meanwhile (a restore
  replaces the whole file). Only sending what is due runs on a worker thread, at start-up and
  every minute: one round at a time (`MainForm.DispatchInBackgroundAsync`), and a message is
  claimed in the database before it is sent, so two rounds never send it twice. The round writes
  no audit entries, so it never competes with the audit chain, and `SimulatedNotificationSender`
  locks its list because both threads call it.
- **A real SMS gateway** would make saving wait for that lesson's messages. It should then leave
  them to the background round (they wait at most a minute), which only needs the save to skip
  its own send.
- **Volume.** `VolumeTests` fills a database with 5,000 students, 10 courses of 500 students and
  100 lessons each (500,000 attendance records) and times what reads the most. On a developer
  laptop (the test's limits are several times higher, for slower computers):

  | Action | Time |
  |---|---|
  | Dashboard | 0.6 s |
  | Student list (5,000 students) | < 0.1 s |
  | Open and save a lesson of 500 students, with its notifications | 0.2 s |
  | History of a course (50,500 records) | 0.1 s |
  | Student and course summary reports | 0.4 s each |
  | Student summary (5,000 rows) as Excel / CSV / PDF | 1.5 / 0.4 / 2.7 s |
  | Backup | 5.7 s |

  The test found that the dashboard took 24 seconds: its counts found the records through the
  index on course and date and then read each one from the table for its status. Migration 9
  replaced that index with one that also holds the status and the student, and the student
  summary report now counts in one pass instead of four queries per student and course.

## Known design limits

- **Static database state.** `Database` keeps the path of the database, its key and the key
  protector in static fields, and `L` keeps the language. One process works with one database in
  one language, which is what this application does, and the state changes only at start-up,
  when the database is opened with the recovery key, and in tests. The cost is that tests can
  not run in parallel (parallelization is off for the test assembly), and that serving several
  databases from one process, as a server for several schools would, needs this state passed in
  as an object. That touches every repository and every test, for no gain in a single-user
  desktop program, so it was left as it is.
