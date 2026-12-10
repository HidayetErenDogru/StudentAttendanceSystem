using System.Collections.Generic;
using System.Data.SQLite;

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
        };

        /// <summary>Runs one SQL statement inside a migration's transaction.</summary>
        public static int Execute(SQLiteConnection conn, SQLiteTransaction tx, string sql)
        {
            using var cmd = new SQLiteCommand(sql, conn, tx);
            return cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// Older versions did not enforce foreign keys, so attendance rows may point to a deleted
        /// student or course. They can not be shown anywhere and block nothing but correctness;
        /// they are removed (the file was backed up first) and the number is reported.
        /// </summary>
        private static string? V1_CleanUpOrphansAndIndex(SQLiteConnection conn, SQLiteTransaction tx)
        {
            int removed = Execute(conn, tx, @"
DELETE FROM Attendance
WHERE StudentID NOT IN (SELECT StudentID FROM Students)
   OR CourseID  NOT IN (SELECT CourseID FROM Courses);");

            // Loading a lesson, history and absence counts all filter by course (and date).
            Execute(conn, tx, "CREATE INDEX IF NOT EXISTS IX_Attendance_Course_Date ON Attendance(CourseID, AttendanceDate);");

            return removed > 0 ? $"removed {removed} orphan attendance record(s)" : null;
        }

        /// <summary>
        /// H6: which students take which course. Before this version every student was listed in
        /// every course, so existing data keeps exactly that: all current students are enrolled in
        /// all current courses. Enrollments can then be edited per course.
        /// </summary>
        private static string? V2_AddEnrollments(SQLiteConnection conn, SQLiteTransaction tx)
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
    }
}
