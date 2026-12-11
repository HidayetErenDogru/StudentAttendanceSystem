# Architecture

The application is a single Windows desktop program (WinForms, .NET 10) with an embedded
SQLite database. The code is split into four layers with one-way dependencies; the rules
are enforced by automated tests (`tests/StudentAttendanceSystem.Tests/ArchitectureTests.cs`).

## Layers

```mermaid
flowchart TB
    subgraph UI["Forms (presentation)"]
        MainForm["MainForm<br/>navigation, theme switch"]
        Pages["Pages<br/>Dashboard · Students · Courses<br/>Enrollments · Take Attendance · History"]
        Controls["Themed controls<br/>AppGrid · WeeklyChart · StatCard · dialogs"]
        Sender["SimulatedNotificationSender<br/>(no real SMS)"]
    end

    subgraph Services["Services (business rules)"]
        StudentService
        CourseService
        EnrollmentService
        AttendanceService
        DashboardService
        PreferencesService
        Policy["AbsencePolicy<br/>AbsenceNotificationPlanner<br/>InputValidator"]
    end

    subgraph Repos["Repositories (data access)"]
        Interfaces["IStudentRepository · ICourseRepository<br/>IEnrollmentRepository · IAttendanceRepository<br/>INotificationOutboxRepository · IDashboardRepository<br/>IPreferencesRepository"]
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

`Program.CreateMainForm` is the composition root: it creates the repositories, services and
pages and passes them in through constructors (no service locator, no static state in the
services). Tests use the same root with a temporary database and fake dialogs.

## Saving attendance

Saving one lesson is a single transaction. Notifications are planned from the changes that
were actually saved, and the `Notifications` table makes sure every student gets at most one SMS
and the instructor at most one alert per lesson, even when a status is changed back and forth.

Each notification goes through an **outbox** (transactional outbox pattern): it is written to
`Outbox` in the same transaction as its once-per-lesson record, and only then sent. Sending is
`NotificationDispatcher`: it claims due messages under a write lock (`BEGIN IMMEDIATE`, status
`Sending` with a 2-minute lease), sends them and marks each one `Sent`, or `Pending` with the
next attempt time (1, 5, 15, 60 minutes), or `Failed` after 5 attempts or a permanent error
(`NotificationDeliveryException` with `Permanent`). A message whose lease runs out (the program
stopped while sending) is claimed again, so delivery is *at least once*. The lesson's messages
are sent right after saving; the main window sends what is due every minute and at start-up;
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
    Service->>Repo: Save statuses (one transaction, upsert per student)
    Repo-->>Service: Changed rows + absence counts
    Service->>Service: AbsenceNotificationPlanner<br/>(new absences, ≥ 3 absent → instructor alert)
    Service->>Outbox: EnqueueOnce (once-per-lesson record + outbox row, one transaction)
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
  index `IX_Attendance_Course_Date`.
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

- One main window with a left navigation menu and six pages; `Ctrl+1` … `Ctrl+6` switch pages.
- Light and dark theme (`Theme`), remembered in `preferences.json` next to the database;
  the first start follows the Windows app theme. Dark title bar, scroll bars and tooltips.
- Per-monitor DPI awareness (PerMonitorV2); sizes are derived from the font, layouts use
  table/flow panels instead of fixed coordinates.
- Pages ask before leaving with unsaved changes; destructive actions ask for confirmation
  with *Cancel* as the default answer; success messages appear inline instead of pop-ups.
