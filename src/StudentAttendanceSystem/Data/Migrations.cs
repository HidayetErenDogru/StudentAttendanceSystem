using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using System.Linq;

namespace StudentAttendanceSystem.Data
{
    /// <summary>
    /// The application's schema history. Version 0 is the original schema created by
    /// <see cref="Database.InitializeDatabase"/>. Never edit a released migration; add a new one.
    /// </summary>
    public static class Migrations
    {
        public static IReadOnlyList<Migration> All { get; } = new List<Migration>
        {
            new(1, "Remove orphan attendance and index attendance by lesson", V1_CleanUpOrphansAndIndex),
            new(2, "Add course enrollments", V2_AddEnrollments),
            new(3, "Add notification log", V3_AddNotificationLog),
            new(4, "Add user accounts", V4_AddUsers),
            new(5, "Assign courses to instructors and protect the last administrator", V5_InstructorsAndLastAdmin),
            new(6, "Add the append-only audit log", V6_AddAuditLog),
            new(7, "Add the notification outbox", V7_AddOutbox),
            new(8, "Accept only known attendance statuses", V8_ValidAttendanceStatus),
            new(9, "Index attendance by lesson with its status", V9_IndexAttendanceWithStatus),
        };

        /// <summary>
        /// The dashboard found the records of a course through the index on course and date and then read
        /// each one from the table for its status: 24 seconds for 500,000 records. This index also holds
        /// the status and the student, so those queries read the index alone (under a second). It starts
        /// with course and date, so it replaces that index and saving costs no more than before.
        /// </summary>
        private static string? V9_IndexAttendanceWithStatus(SqliteConnection conn, SqliteTransaction tx)
        {
            Execute(conn, tx, "CREATE INDEX IF NOT EXISTS IX_Attendance_Course_Date_Status ON Attendance(CourseID, AttendanceDate, Status, StudentID);");
            Execute(conn, tx, "DROP INDEX IF EXISTS IX_Attendance_Course_Date;");
            return null;
        }

        /// <summary>
        /// Attendance statuses were only checked by the user interface. Triggers now refuse any
        /// other value on insert and update (a CHECK constraint would need the table to be rebuilt).
        /// Rows saved before keep their value, so nothing is guessed; the report says how many there are.
        /// </summary>
        private static string? V8_ValidAttendanceStatus(SqliteConnection conn, SqliteTransaction tx)
        {
            // A frozen snapshot of AttendanceStatus.All, like every migration.
            const string valid = "('Present', 'Absent', 'Excused')";
            Execute(conn, tx, "CREATE TRIGGER TR_Attendance_ValidStatus_Insert BEFORE INSERT ON Attendance WHEN NEW.Status NOT IN " + valid +
                              " BEGIN SELECT RAISE(ABORT, 'INVALID_ATTENDANCE_STATUS'); END;");
            Execute(conn, tx, "CREATE TRIGGER TR_Attendance_ValidStatus_Update BEFORE UPDATE OF Status ON Attendance WHEN NEW.Status NOT IN " + valid +
                              " BEGIN SELECT RAISE(ABORT, 'INVALID_ATTENDANCE_STATUS'); END;");

            using var count = new SqliteCommand("SELECT COUNT(*) FROM Attendance WHERE Status NOT IN " + valid + ";", conn, tx);
            long unknown = count.ScalarInt64();
            return unknown == 0 ? null
                : $"{unknown} attendance record(s) have a status other than Present, Absent or Excused; they are kept unchanged";
        }

        /// <summary>
        /// Phase 8.6: the notification outbox. A notification is written here in the same transaction
        /// that records it in the Notifications log (at most one per lesson), and is then sent and
        /// retried from here. Course, lesson and recipient are copied, so the text that is sent is
        /// the text that was decided. Rows go with their student or course when those are deleted.
        /// </summary>
        private static string? V7_AddOutbox(SqliteConnection conn, SqliteTransaction tx)
        {
            Execute(conn, tx, @"
CREATE TABLE Outbox (
    OutboxID        INTEGER PRIMARY KEY AUTOINCREMENT,
    Kind            TEXT NOT NULL CHECK (Kind IN ('StudentAbsence', 'InstructorAlert')),
    CourseID        INTEGER NOT NULL REFERENCES Courses(CourseID),
    CourseName      TEXT NOT NULL,
    AttendanceDate  TEXT NOT NULL,
    StudentID       INTEGER REFERENCES Students(StudentID),
    Recipient       TEXT NOT NULL CHECK (length(Recipient) BETWEEN 1 AND 100),
    RecipientName   TEXT NOT NULL DEFAULT '',
    Address         TEXT,
    Body            TEXT NOT NULL CHECK (length(Body) BETWEEN 1 AND 1000),
    Count           INTEGER NOT NULL DEFAULT 0,
    Status          TEXT NOT NULL CHECK (Status IN ('Pending', 'Sending', 'Sent', 'Failed', 'Cancelled')),
    Attempts        INTEGER NOT NULL DEFAULT 0 CHECK (Attempts >= 0),
    CreatedAt       TEXT NOT NULL,
    NextAttemptAt   TEXT,
    LockedUntil     TEXT,
    SentAt          TEXT,
    LastError       TEXT CHECK (LastError IS NULL OR length(LastError) <= 500),
    CHECK ((Kind = 'StudentAbsence') = (StudentID IS NOT NULL))
);");
            Execute(conn, tx, "CREATE UNIQUE INDEX UX_Outbox_Lesson ON Outbox(Kind, CourseID, AttendanceDate, IFNULL(StudentID, 0));");
            Execute(conn, tx, "CREATE INDEX IX_Outbox_Due ON Outbox(Status, NextAttemptAt);");
            Execute(conn, tx, "CREATE INDEX IX_Outbox_Student ON Outbox(StudentID);");
            return null;
        }

        /// <summary>
        /// Phase 8.3: the audit log. No foreign keys, so entries stay when users, students or
        /// courses are deleted. Triggers refuse every UPDATE and DELETE, so entries can only be
        /// added; each entry is chained to the previous one by a SHA-256 hash (see AuditChain).
        /// </summary>
        private static string? V6_AddAuditLog(SqliteConnection conn, SqliteTransaction tx)
        {
            Execute(conn, tx, @"
CREATE TABLE AuditLog (
    AuditID       INTEGER PRIMARY KEY,
    OccurredAt    TEXT NOT NULL CHECK (OccurredAt LIKE '____-__-__T__:__:__.___Z'),
    UserID        INTEGER,
    UserName      TEXT CHECK (UserName IS NULL OR length(UserName) <= 32),
    Action        TEXT NOT NULL CHECK (length(Action) BETWEEN 1 AND 40),
    Outcome       TEXT NOT NULL CHECK (Outcome IN ('Success', 'Failure', 'Denied')),
    EntityType    TEXT CHECK (EntityType IS NULL OR length(EntityType) <= 20),
    EntityID      INTEGER,
    Details       TEXT CHECK (Details IS NULL OR length(Details) <= 500),
    PreviousHash  TEXT NOT NULL CHECK (length(PreviousHash) = 64),
    Hash          TEXT NOT NULL UNIQUE CHECK (length(Hash) = 64)
);");
            Execute(conn, tx, "CREATE INDEX IX_AuditLog_OccurredAt ON AuditLog(OccurredAt);");
            Execute(conn, tx, "CREATE INDEX IX_AuditLog_User ON AuditLog(UserName);");
            // INSERT OR REPLACE deletes the conflicting row without firing DELETE triggers, so inserts
            // are checked too: a new entry must come after the last one and continue its hash chain.
            Execute(conn, tx, @"
CREATE TRIGGER TR_AuditLog_AppendOnly BEFORE INSERT ON AuditLog
WHEN NEW.AuditID IS NULL
  OR NEW.AuditID <= IFNULL((SELECT MAX(AuditID) FROM AuditLog), 0)
  OR EXISTS (SELECT 1 FROM AuditLog WHERE Hash = NEW.Hash)
  OR NEW.PreviousHash IS NOT IFNULL((SELECT Hash FROM AuditLog ORDER BY AuditID DESC LIMIT 1), '" + Models.AuditChain.Genesis + @"')
BEGIN SELECT RAISE(ABORT, 'AUDIT_LOG_IS_APPEND_ONLY'); END;");
            Execute(conn, tx, "CREATE TRIGGER TR_AuditLog_NoUpdate BEFORE UPDATE ON AuditLog BEGIN SELECT RAISE(ABORT, 'AUDIT_LOG_IS_APPEND_ONLY'); END;");
            Execute(conn, tx, "CREATE TRIGGER TR_AuditLog_NoDelete BEFORE DELETE ON AuditLog BEGIN SELECT RAISE(ABORT, 'AUDIT_LOG_IS_APPEND_ONLY'); END;");
            return null;
        }

        /// <summary>Runs one SQL statement inside a migration's transaction.</summary>
        public static int Execute(SqliteConnection conn, SqliteTransaction tx, string sql)
        {
            using var cmd = new SqliteCommand(sql, conn, tx);
            return cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// Older versions did not enforce foreign keys, so attendance rows may point to a deleted
        /// student or course. They can not be shown anywhere and block nothing but correctness;
        /// they are removed (the file was backed up first) and the number is reported.
        /// </summary>
        private static string? V1_CleanUpOrphansAndIndex(SqliteConnection conn, SqliteTransaction tx)
        {
            const string orphanFilter = @"
WHERE StudentID NOT IN (SELECT StudentID FROM Students)
   OR CourseID  NOT IN (SELECT CourseID FROM Courses)";

            // List the rows first, so the report says exactly which records were removed.
            var orphans = new List<string>();
            using (var list = new SqliteCommand(
                "SELECT AttendanceID, StudentID, CourseID, AttendanceDate, Status FROM Attendance" + orphanFilter + " ORDER BY AttendanceID;",
                conn, tx))
            using (var reader = list.ExecuteReader())
            {
                while (reader.Read())
                {
                    orphans.Add($"#{reader.GetInt64(0)} (student {reader.GetValue(1)}, course {reader.GetValue(2)}, " +
                                $"{reader.GetValue(3)}, {reader.GetValue(4)})");
                }
            }

            int removed = Execute(conn, tx, "DELETE FROM Attendance" + orphanFilter + ";");
            if (removed != orphans.Count)
                throw new InvalidOperationException($"Expected to remove {orphans.Count} orphan record(s) but removed {removed}.");

            // Loading a lesson, history and absence counts all filter by course (and date).
            Execute(conn, tx, "CREATE INDEX IF NOT EXISTS IX_Attendance_Course_Date ON Attendance(CourseID, AttendanceDate);");

            if (removed == 0) return null;

            const int listed = 20;
            string details = string.Join(", ", orphans.Take(listed));
            if (orphans.Count > listed) details += $", ... and {orphans.Count - listed} more";
            return $"removed {removed} orphan attendance record(s) (kept in the backup): {details}";
        }

        /// <summary>
        /// H6: which students take which course. Before this version every student was listed in
        /// every course, so existing data keeps exactly that: all current students are enrolled in
        /// all current courses. Enrollments can then be edited per course.
        /// </summary>
        private static string? V2_AddEnrollments(SqliteConnection conn, SqliteTransaction tx)
        {
            Execute(conn, tx, @"
CREATE TABLE Enrollments (
    StudentID  INTEGER NOT NULL REFERENCES Students(StudentID),
    CourseID   INTEGER NOT NULL REFERENCES Courses(CourseID),
    PRIMARY KEY (CourseID, StudentID)
);");
            Execute(conn, tx, "CREATE INDEX IX_Enrollments_Student ON Enrollments(StudentID);");

            int enrolled = Execute(conn, tx, @"
INSERT INTO Enrollments (StudentID, CourseID)
SELECT S.StudentID, C.CourseID FROM Students S CROSS JOIN Courses C;");

            return enrolled > 0 ? $"enrolled existing students in existing courses ({enrolled} enrollment(s))" : null;
        }

        /// <summary>
        /// Remembers which notifications were sent for a lesson, so a student marked
        /// Absent -> Present -> Absent on the same day gets one SMS, and the instructor one alert.
        /// Absences that already exist are treated as notified, so the upgrade sends nothing.
        /// </summary>
        private static string? V3_AddNotificationLog(SqliteConnection conn, SqliteTransaction tx)
        {
            Execute(conn, tx, @"
CREATE TABLE Notifications (
    NotificationID  INTEGER PRIMARY KEY AUTOINCREMENT,
    Kind            TEXT NOT NULL CHECK (Kind IN ('StudentAbsence', 'InstructorAlert')),
    CourseID        INTEGER NOT NULL REFERENCES Courses(CourseID),
    AttendanceDate  TEXT NOT NULL,
    StudentID       INTEGER REFERENCES Students(StudentID),
    SentAt          TEXT NOT NULL,
    CHECK ((Kind = 'StudentAbsence') = (StudentID IS NOT NULL))
);");
            // One notification of each kind per lesson (and per student for SMS).
            Execute(conn, tx, @"
CREATE UNIQUE INDEX UX_Notifications_Lesson
    ON Notifications(Kind, CourseID, AttendanceDate, IFNULL(StudentID, 0));");
            Execute(conn, tx, "CREATE INDEX IX_Notifications_Student ON Notifications(StudentID);");

            int sms = Execute(conn, tx, @"
INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt)
SELECT 'StudentAbsence', CourseID, AttendanceDate, StudentID, 'before-upgrade'
FROM Attendance WHERE Status = 'Absent';");

            // 3 = the instructor alert threshold when this migration was written. A migration is a
            // frozen snapshot, so the number is written here rather than read from the services.
            int alerts = Execute(conn, tx, @"
INSERT INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt)
SELECT 'InstructorAlert', CourseID, AttendanceDate, NULL, 'before-upgrade'
FROM Attendance WHERE Status = 'Absent'
GROUP BY CourseID, AttendanceDate
HAVING COUNT(*) >= 3;");

            return sms + alerts > 0
                ? $"marked existing absences as notified ({sms} SMS, {alerts} instructor alert(s))"
                : null;
        }

        /// <summary>
        /// Phase 8.1: user accounts for signing in. The table starts empty: the application asks for
        /// the first administrator on the next start. No default account or password exists.
        /// </summary>
        private static string? V4_AddUsers(SqliteConnection conn, SqliteTransaction tx)
        {
            Execute(conn, tx, @"
CREATE TABLE Users (
    UserID              INTEGER PRIMARY KEY AUTOINCREMENT,
    UserName            TEXT NOT NULL COLLATE NOCASE UNIQUE CHECK (length(UserName) BETWEEN 3 AND 32),
    DisplayName         TEXT NOT NULL CHECK (length(DisplayName) BETWEEN 1 AND 100),
    PasswordHash        TEXT NOT NULL CHECK (PasswordHash LIKE 'PBKDF2-%'),
    Role                TEXT NOT NULL CHECK (Role IN ('Admin', 'Instructor')),
    IsActive            INTEGER NOT NULL DEFAULT 1 CHECK (IsActive IN (0, 1)),
    MustChangePassword  INTEGER NOT NULL DEFAULT 0 CHECK (MustChangePassword IN (0, 1)),
    FailedLoginCount    INTEGER NOT NULL DEFAULT 0 CHECK (FailedLoginCount >= 0),
    LockoutUntil        TEXT,
    RecoveryCodeHash    TEXT,
    CreatedAt           TEXT NOT NULL,
    LastLoginAt         TEXT
);");
            return null;
        }

        /// <summary>
        /// Phase 8.2: a course can be assigned to an instructor account (instructors only see their
        /// own courses). Existing courses stay unassigned until an administrator assigns them.
        /// The triggers keep at least one active administrator, even against direct SQL changes.
        /// </summary>
        private static string? V5_InstructorsAndLastAdmin(SqliteConnection conn, SqliteTransaction tx)
        {
            Execute(conn, tx, "ALTER TABLE Courses ADD COLUMN InstructorUserID INTEGER REFERENCES Users(UserID) ON DELETE SET NULL;");
            Execute(conn, tx, "CREATE INDEX IX_Courses_Instructor ON Courses(InstructorUserID);");

            const string lastAdmin = @"
    WHEN OLD.Role = 'Admin' AND OLD.IsActive = 1
     AND (SELECT COUNT(*) FROM Users WHERE Role = 'Admin' AND IsActive = 1) = 0
BEGIN
    SELECT RAISE(ABORT, 'LAST_ACTIVE_ADMIN');
END;";
            Execute(conn, tx, "CREATE TRIGGER TR_Users_KeepLastAdmin_Update AFTER UPDATE OF Role, IsActive ON Users" + lastAdmin);
            Execute(conn, tx, "CREATE TRIGGER TR_Users_KeepLastAdmin_Delete AFTER DELETE ON Users" + lastAdmin);
            return null;
        }
    }
}
